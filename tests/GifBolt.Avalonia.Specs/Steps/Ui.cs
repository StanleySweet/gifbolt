// SPDX-License-Identifier: MIT
using System;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Skia;
using Avalonia.Threading;

[assembly: AvaloniaTestApplication(typeof(GifBolt.Avalonia.Specs.Program))]

namespace GifBolt.Avalonia.Specs
{
    public sealed class App : Application
    {
        // A theme is needed: without it a ScrollViewer has no template and cannot scroll.
        public override void Initialize() => this.Styles.Add(new global::Avalonia.Themes.Simple.SimpleTheme());
    }

    public static class Program
    {
        public static AppBuilder BuildAvaloniaApp()
            => AppBuilder.Configure<App>().UseSkia().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });
    }

    /// <summary>One headless Avalonia UI thread shared by every scenario.</summary>
    internal static class Ui
    {
        private static readonly HeadlessUnitTestSession Session = HeadlessUnitTestSession.GetOrStartForAssembly(typeof(Ui).Assembly)!;

        public static T Invoke<T>(Func<T> func) => Session.Dispatch(func, CancellationToken.None).GetAwaiter().GetResult();

        public static void Invoke(Action action) => Invoke(() =>
        {
            action();
            return 0;
        });

        /// <summary>Polls a condition inside one async dispatch: the UI loop keeps running (timers fire) and the services stay in scope for background work.</summary>
        public static bool WaitFor(Func<bool> condition, int timeoutMs = 10000)
            => Session.Dispatch(
                async () =>
                {
                    var end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
                    while (DateTime.UtcNow < end)
                    {
                        // The headless render timer is manual: layout only runs when a tick is forced.
                        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
                        Dispatcher.UIThread.RunJobs();
                        if (condition())
                        {
                            return true;
                        }

                        await System.Threading.Tasks.Task.Delay(20);
                    }

                    return condition();
                },
                CancellationToken.None).GetAwaiter().GetResult();
    }
}
