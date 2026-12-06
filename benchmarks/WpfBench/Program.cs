// SPDX-License-Identifier: MIT
// Same source is compiled against GifBolt.Wpf and against the XamlAnimatedGif NuGet package:
// both expose the XamlAnimatedGif API, so the numbers compare like for like.
using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using XamlAnimatedGif;

namespace WpfBench
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string gif = Path.GetFullPath(args.Length > 0 ? args[0] : Path.Combine(AppContext.BaseDirectory, "sample.gif"));
            int count = args.Length > 1 ? int.Parse(args[1]) : 8;
            int seconds = args.Length > 2 ? int.Parse(args[2]) : 10;
            string label = args.Length > 3 ? args[3] : "lib";

            // "d3d" draws through D3DImage (GifBolt only); anything else uses the default WriteableBitmap mode.
            bool d3d = args.Length > 4 && args[4] == "d3d";

            // "native" turns off shrinking to the displayed size (GifBolt only), the behavior before DownscaleToDisplay.
            bool native = args.Length > 4 && args[4] == "native";

            // Displayed size of every image in layout units.
            int size = args.Length > 5 ? int.Parse(args[5]) : 128;
#if GIFBOLT
            if (d3d && !D3DUsable(gif))
            {
                Console.WriteLine("| {0} | {1} | skipped: D3D9Ex device or texture not available on this machine | | | | | | | |", label, count);
                return 0;
            }
#else
            if (d3d)
            {
                Console.WriteLine("| {0} | {1} | skipped: no D3DImage mode in this library | | | | | | | |", label, count);
                return 0;
            }
#endif

            AppDomain.MonitoringIsEnabled = true;
            var app = new Application();
            var panel = new WrapPanel();
            var window = new Window { Content = panel, Width = 800, Height = 600, Left = 0, Top = 0 };
            long frames = 0;
            int loaded = 0;
            var images = new Image[count];
            for (int i = 0; i < count; i++)
            {
                var image = new Image { Width = size, Height = size };
                images[i] = image;
                panel.Children.Add(image);
                AnimationBehavior.AddLoadedHandler(image, (s, e) =>
                {
                    Interlocked.Increment(ref loaded);
                    var animator = AnimationBehavior.GetAnimator(image);
                    if (animator != null)
                    {
                        animator.CurrentFrameChanged += (a, b) => Interlocked.Increment(ref frames);
                    }
                });
#if GIFBOLT
                if (native)
                {
                    AnimationBehavior.SetDownscaleToDisplay(image, false);
                }

                if (d3d)
                {
                    AnimationBehavior.SetRenderMode(image, GifBolt.Wpf.GifRenderMode.D3DImage);
                }
#endif
                AnimationBehavior.SetSourceUri(image, new Uri(gif));
            }

            window.Show();

            // UI-thread load: time spent inside dispatcher operations, and how late a 10 ms probe timer fires
            // (a frame that blocks the UI shows up as lateness).
            var opClock = new Stopwatch();
            long busyTicks = 0;
            window.Dispatcher.Hooks.OperationStarted += (s, e) => opClock.Restart();
            window.Dispatcher.Hooks.OperationCompleted += (s, e) => busyTicks += opClock.ElapsedTicks;
            var late = new System.Collections.Generic.List<double>();
            var probeClock = Stopwatch.StartNew();
            double lastProbe = 0;
            bool measuring = false;
            var probe = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
            probe.Tick += (s, e) =>
            {
                double now = probeClock.Elapsed.TotalMilliseconds;
                if (measuring)
                {
                    late.Add(Math.Max(0, now - lastProbe - 10));
                }

                lastProbe = now;
            };
            probe.Start();

            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
            var proc = Process.GetCurrentProcess();
            Stopwatch? wall = null;
            TimeSpan cpuStart = TimeSpan.Zero;
            long allocStart = 0;
            long framesStart = 0;
            var giveUp = Stopwatch.StartNew();
            int exit = 0;
            timer.Tick += (s, e) =>
            {
                if (wall == null)
                {
                    if (loaded == count)
                    {
                        wall = Stopwatch.StartNew();
                        proc.Refresh();
                        cpuStart = proc.TotalProcessorTime;
                        allocStart = AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize;
                        framesStart = Interlocked.Read(ref frames);
                        busyTicks = 0;
                        measuring = true;
                    }
                    else if (giveUp.Elapsed > TimeSpan.FromSeconds(60))
                    {
                        Console.Error.WriteLine("images never loaded");
                        exit = 1;
                        app.Shutdown();
                    }

                    return;
                }

                if (wall.Elapsed < TimeSpan.FromSeconds(seconds))
                {
                    return;
                }

                measuring = false;
                proc.Refresh();
                double busyPct = busyTicks * 100.0 / Stopwatch.Frequency / wall.Elapsed.TotalSeconds;
                late.Sort();
                double p95 = late.Count > 0 ? late[(int)(late.Count * 0.95)] : 0;
                double max = late.Count > 0 ? late[late.Count - 1] : 0;
                double wallS = wall.Elapsed.TotalSeconds;
                double cpuS = (proc.TotalProcessorTime - cpuStart).TotalSeconds;
                double allocMb = (AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize - allocStart) / 1048576.0;
                long fr = Interlocked.Read(ref frames) - framesStart;
                Console.WriteLine(
                    "| {0} | {1} | {2:F1} | {3:F1} % | {4:F1} | {5:F1} | {6:F0} | {7:F1} % | {8:F0} | {9:F0} |",
                    label,
                    count,
                    fr / wallS,
                    cpuS / wallS * 100,
                    allocMb / wallS,
                    proc.PeakWorkingSet64 / 1048576.0,
                    proc.PrivateMemorySize64 / 1048576.0,
                    busyPct,
                    p95,
                    max);
                app.Shutdown();
            };
            timer.Start();
            app.Run();
            return exit;
        }

#if GIFBOLT
        // The same player the D3D controller makes: a D3D9Ex device that can upload a frame to a texture.
        // Without a usable device (no GPU, no software adapter) the D3D rows are skipped, not faked.
        private static bool D3DUsable(string gif)
        {
            try
            {
                using (var player = GifBolt.GifPlayer.CreateWithBackend(GifBolt.GifPlayer.Backend.D3D9Ex))
                {
                    if (player == null || !player.Load(gif) || !player.TryGetFramePixelsBgra32PremultipliedBuffer(0, out var pixels))
                    {
                        return false;
                    }

                    using (pixels)
                    {
                        return player.UploadGpuPixels(pixels.DataPointer, pixels.SizeInBytes) != IntPtr.Zero;
                    }
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("D3D9Ex probe failed: " + ex.Message);
                return false;
            }
        }
#endif
    }
}
