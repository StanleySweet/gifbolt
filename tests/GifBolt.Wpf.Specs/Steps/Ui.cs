// SPDX-License-Identifier: MIT
using System;
using System.Threading;
using System.Windows.Threading;

namespace GifBolt.Wpf.Specs
{
    /// <summary>One STA thread with a running Dispatcher; every WPF object of the specs lives on it.</summary>
    internal static class Ui
    {
        private static readonly Dispatcher Dispatch = Start();

        public static T Invoke<T>(Func<T> func) => Dispatch.Invoke(func);

        public static void Invoke(Action action) => Dispatch.Invoke(action);

        /// <summary>Polls a condition on the UI thread while it keeps pumping messages.</summary>
        public static bool WaitFor(Func<bool> condition, int timeoutMs = 10000)
        {
            var end = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < end)
            {
                if (Invoke(condition))
                {
                    return true;
                }

                Thread.Sleep(20);
            }

            return Invoke(condition);
        }

        private static Dispatcher Start()
        {
            Dispatcher? dispatcher = null;
            using (var ready = new ManualResetEventSlim())
            {
                var thread = new Thread(() =>
                {
                    dispatcher = Dispatcher.CurrentDispatcher;
                    ready.Set();
                    Dispatcher.Run();
                })
                {
                    IsBackground = true,
                    Name = "WPF specs UI",
                };
                thread.SetApartmentState(ApartmentState.STA);
                thread.Start();
                ready.Wait();
            }

            return dispatcher!;
        }
    }
}
