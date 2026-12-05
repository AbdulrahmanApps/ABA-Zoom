using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ABAZoom;

/// <summary>Run with --selftest FOLDER. Used by the build to test the app and take screenshots.</summary>
static class SelfTest
{
    public static async Task<int> RunAsync(string dir)
    {
        var work = Path.Combine(dir, "work");
        var shots = Path.Combine(dir, "screenshots");
        Directory.CreateDirectory(work); Directory.CreateDirectory(shots);
        Environment.SetEnvironmentVariable("ABA_DATA_DIR", work);
        var log = new StringBuilder();
        int failures = 0;
        async Task Test(string name, Func<Task> body)
        {
            try { await body(); log.AppendLine("PASS " + name); }
            catch (Exception e) { failures++; log.AppendLine($"FAIL {name}: {e}"); }
        }
        static void Check(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }

        await Test("settings are saved next to the app", () =>
        {
            new Config { Zoom = 4, Size = 400, Circle = false, Mode = "toggle", Kind = "key", Vk = 0x71 }.Save();
            var c = Config.Load();
            Check(c.Zoom == 4 && c.Size == 400 && !c.Circle && !c.Hold && c.TriggerName == "F2", c.TriggerName);
            File.WriteAllText(Path.Combine(work, "abazoom.json"), "{\"zoom\":99,\"size\":5,\"button\":9}");
            c = Config.Load();
            Check(c.Zoom == 2.5 && c.Size == 200 && c.Button == 2, "bad values not repaired");
            return Task.CompletedTask;
        });

        await Test("hold, toggle, escape and rebinding", () =>
        {
            var c = new Config(); bool visible = false; var seen = new List<ZoomAction>();
            var t = new TriggerLogic(() => c, () => visible, seen.Add);
            Check(t.Handle(true, 2, true, false) && t.Handle(true, 2, false, false), "middle button not taken");
            Check(seen.SequenceEqual([ZoomAction.Show, ZoomAction.Hide]), "hold");
            Check(!t.Handle(true, 0, true, false) && !t.Handle(false, 0x1B, true, false), "other input taken");
            seen.Clear(); c.Mode = "toggle"; t.Handle(true, 2, true, false); t.Handle(true, 2, false, false);
            Check(seen.SequenceEqual([ZoomAction.Toggle]), "toggle");
            seen.Clear(); visible = true; Check(t.Handle(false, 0x1B, true, false) && t.Handle(false, 0x1B, false, false), "escape");
            Check(seen.SequenceEqual([ZoomAction.Hide]), "escape hides");
            t.Recording = true; Check(!t.Handle(true, 0, true, true), "cancel button blocked");
            t.Handle(false, 0x20, true, false); t.Handle(false, 0x20, false, false);
            Check(c.Kind == "key" && c.Vk == 0x20 && !t.Recording && c.TriggerName == "Space", "rebind");
            return Task.CompletedTask;
        });

        await Test("start with Windows", () =>
        {
            StartWithWindows.Set(true); Check(StartWithWindows.IsSet(), "not set");
            StartWithWindows.Set(false); Check(!StartWithWindows.IsSet(), "not removed");
            return Task.CompletedTask;
        });

        await Test("real middle button and Esc drive the zoom window", async () =>
        {
            using var zoomer = new Zoomer(new Config());
            Check(zoomer.Working, "magnifier did not start");
            Native.SetCursorPos(500, 400);
            async Task Wait(bool visible, string what)
            {
                for (int i = 0; i < 100 && zoomer.Showing != visible; i++) await Task.Delay(30);
                Check(zoomer.Showing == visible, what);
            }
            Native.mouse_event(0x20, 0, 0, 0, IntPtr.Zero); await Wait(true, "did not open");
            await Task.Delay(500);
            try
            {
                using var bmp = new System.Drawing.Bitmap(500, 420);
                using (var g = System.Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(250, 190, 0, 0, bmp.Size);
                // Kept out of the screenshots folder: it shows whatever is on the screen.
                bmp.Save(Path.Combine(work, "lens.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or System.Runtime.InteropServices.ExternalException) { log.AppendLine("note: screen capture unavailable"); }
            Native.mouse_event(0x40, 0, 0, 0, IntPtr.Zero); await Wait(false, "did not close on release");
            zoomer.Config.Mode = "toggle";
            Native.mouse_event(0x20, 0, 0, 0, IntPtr.Zero); Native.mouse_event(0x40, 0, 0, 0, IntPtr.Zero); await Wait(true, "toggle did not open");
            Native.keybd_event(0x1B, 0, 0, IntPtr.Zero); Native.keybd_event(0x1B, 0, 2, IntPtr.Zero); await Wait(false, "Esc did not close");
        });

        await Test("every window size, shape and zoom level opens", async () =>
        {
            using var zoomer = new Zoomer(new Config { Mode = "toggle" });
            foreach (var shape in new[] { false, true })
                for (int size = 200; size <= 640; size += 20)
                {
                    zoomer.Config.Circle = shape; zoomer.Config.Size = size; zoomer.Config.Zoom = size % 40 == 0 ? 1.5 : 8;
                    zoomer.Changed(); zoomer.Open();
                    await Task.Delay(40);
                    Check(zoomer.Showing, $"did not open at {size}");
                }
        });

        await Test("dragging the sliders with the mouse, zoom open and closed", async () =>
        {
            using var zoomer = new Zoomer(new Config { Mode = "toggle" });
            var window = new MainWindow(zoomer) { WindowStartupLocation = WindowStartupLocation.Manual, Left = 20, Top = 20, Topmost = true };
            window.Show(); window.Activate();
            await Task.Delay(700);
            foreach (var open in new[] { false, true })
            {
                zoomer.Config.Size = 340; window.SizeSlider.Value = 340;
                if (open) zoomer.Open();
                await Task.Delay(200);
                var slider = window.SizeSlider;
                var from = slider.PointToScreen(new Point(5.5 + (340 - 200) / 440.0 * (slider.ActualWidth - 11), slider.ActualHeight / 2));
                var to = slider.PointToScreen(new Point(slider.ActualWidth - 6, slider.ActualHeight / 2));
                var low = slider.PointToScreen(new Point(6, slider.ActualHeight / 2));
                Native.SetCursorPos((int)from.X, (int)from.Y); await Task.Delay(100);
                Native.mouse_event(0x02, 0, 0, 0, IntPtr.Zero); await Task.Delay(100);
                var seen = new HashSet<int>();
                foreach (var end in new[] { to, low, to })
                    for (int i = 1; i <= 20; i++)
                    {
                        var start = end == low ? to : low;
                        Native.SetCursorPos((int)(start.X + (end.X - start.X) * i / 20), (int)end.Y);
                        Native.mouse_event(0x01, 0, 0, 0, IntPtr.Zero);
                        await Task.Delay(25);
                        seen.Add(zoomer.Config.Size);
                    }
                Native.mouse_event(0x04, 0, 0, 0, IntPtr.Zero); await Task.Delay(600);
                Check(seen.Count > 5, $"slider did not move ({seen.Count})");
                zoomer.Close(); zoomer.Open(); await Task.Delay(200);
                Check(zoomer.Showing, "did not open after resizing");
                zoomer.Close();
            }
            Check(Config.Load().Size == zoomer.Config.Size, "size not saved");
            window.Hide();
        });

        await Test("scroll wheel changes the zoom while it is open", async () =>
        {
            using var zoomer = new Zoomer(new Config { Mode = "toggle" });
            Native.SetCursorPos(900, 500);
            Check(!zoomer.Logic.Scroll(120, false), "wheel taken while closed");
            zoomer.Open();
            Native.mouse_event(0x800, 0, 0, 120, IntPtr.Zero);
            for (int i = 0; i < 100 && zoomer.Config.Zoom == 2.5; i++) await Task.Delay(30);
            Check(zoomer.Config.Zoom == 3, $"zoom {zoomer.Config.Zoom}");
            Native.mouse_event(0x800, 0, 0, -120, IntPtr.Zero);
            for (int i = 0; i < 100 && zoomer.Config.Zoom == 3; i++) await Task.Delay(30);
            Check(zoomer.Config.Zoom == 2.5, $"zoom {zoomer.Config.Zoom}");
        });

        await Test("reads a GitHub release", () =>
        {
            var json = "{\"tag_name\":\"v9.0.0\",\"assets\":[{\"name\":\"ABAZoom.exe\",\"browser_download_url\":\"https://example.invalid/a.exe\"}]}";
            Check(Updates.FromRelease(json, Updates.Current).Available, "not detected");
            return Task.CompletedTask;
        });

        await Test("update replaces the old exe", async () =>
        {
            var target = Path.Combine(work, "old app.exe");
            File.WriteAllText(target, "old");
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false };
            foreach (var a in new[] { "--apply-update", target, "0" }) start.ArgumentList.Add(a);
            start.Environment["ABA_NO_RESTART"] = "1";
            using var p = Process.Start(start)!;
            await p.WaitForExitAsync(new CancellationTokenSource(60000).Token);
            Check(p.ExitCode == 0 && new FileInfo(target).Length == new FileInfo(Environment.ProcessPath!).Length, "not replaced");
        });

        await Test("screenshots", async () =>
        {
            using var zoomer = new Zoomer(new Config());
            var window = new MainWindow(zoomer) { WindowStartupLocation = WindowStartupLocation.Manual, Left = 0, Top = 0 };
            window.Show();
            async Task Shot(string name)
            {
                await window.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                await Task.Delay(400);
                var root = window.Root;
                var bmp = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                bmp.Render(root);
                var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
                using var fs = File.Create(Path.Combine(shots, name + ".png")); enc.Save(fs);
            }
            await Shot("1-zoom");
            window.ShowAbout();
            Check(Credit.IsOn(window.AboutStack), "credit missing");
            await Shot("2-about");
            window.Hide();
        });

        log.AppendLine(failures == 0 ? "ALL TESTS PASSED" : $"{failures} TEST(S) FAILED");
        File.WriteAllText(Path.Combine(dir, "selftest.log"), log.ToString());
        return failures == 0 ? 0 : 1;
    }
}
