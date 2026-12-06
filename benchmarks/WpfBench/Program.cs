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

            AppDomain.MonitoringIsEnabled = true;
            var app = new Application();
            var panel = new WrapPanel();
            var window = new Window { Content = panel, Width = 800, Height = 600, Left = 0, Top = 0 };
            long frames = 0;
            int loaded = 0;
            var images = new Image[count];
            for (int i = 0; i < count; i++)
            {
                var image = new Image { Width = 128, Height = 128 };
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
                AnimationBehavior.SetSourceUri(image, new Uri(gif));
            }

            window.Show();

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

                proc.Refresh();
                double wallS = wall.Elapsed.TotalSeconds;
                double cpuS = (proc.TotalProcessorTime - cpuStart).TotalSeconds;
                double allocMb = (AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize - allocStart) / 1048576.0;
                long fr = Interlocked.Read(ref frames) - framesStart;
                Console.WriteLine(
                    "| {0} | {1} | {2:F1} | {3:F1} % | {4:F1} | {5:F1} | {6:F0} |",
                    label,
                    count,
                    fr / wallS,
                    cpuS / wallS * 100,
                    allocMb / wallS,
                    proc.PeakWorkingSet64 / 1048576.0,
                    proc.PrivateMemorySize64 / 1048576.0);
                app.Shutdown();
            };
            timer.Start();
            app.Run();
            return exit;
        }
    }
}
