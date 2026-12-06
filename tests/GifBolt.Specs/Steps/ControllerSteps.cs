// SPDX-License-Identifier: MIT
using System;
using Reqnroll;
using Xunit;

namespace GifBolt.Specs
{
    /// <summary>Exposes the protected API of the controller base for tests.</summary>
    internal sealed class TestController : GifAnimationControllerBase
    {
        protected override GifPlayer CreatePlayer() => new GifPlayer();

        /// <summary>Held by the worker thread inside PrepareInBackground until the spec lets it go.</summary>
        public System.Threading.ManualResetEventSlim? Gate { get; set; }

        public System.Threading.ManualResetEventSlim Reached { get; } = new System.Threading.ManualResetEventSlim();

        protected override void PrepareInBackground()
        {
            if (this.Gate != null)
            {
                this.Reached.Set();
                this.Gate.Wait(TimeSpan.FromSeconds(10));
            }
        }

        protected override void AttachOnUi()
        {
        }

        // The "UI thread" of the specs is the calling thread: posted work runs when the test pumps it.
        public System.Collections.Generic.Queue<Action> Posted { get; } = new System.Collections.Generic.Queue<Action>();

        protected override void PostToUi(Action action)
        {
            lock (this.Posted)
            {
                this.Posted.Enqueue(action);
            }
        }

        protected override void OnAnimationStarted() => this.Started++;

        protected override void OnAnimationCompleted() => this.Completed++;

        public int Started { get; private set; }

        public int Completed { get; private set; }

        public string CurrentState => this.State.ToString();

        public void Load(string path, Action? onLoaded = null, Action<Exception>? onError = null) => this.BeginLoad(path, null, onLoaded, onError);

        // What AdvanceTick does when the last repetition is done.
        public void Finish()
        {
            this.Stop();
            this.MarkComplete();
        }

        public void Attach(GifPlayer player)
        {
            this.Player = player;
            this.CreateContext();
        }

        public void AttachLater(GifPlayer player) => this.Player = player;

        public bool Create() => this.CreateContext();

        public ScalingFilter Filter => this.CurrentScalingFilter;

        public (string Result, int Frame) Tick()
        {
            var r = this.AdvanceTick(out int frame, out _);
            if (r == TickResult.Frame)
            {
                this.FrameShown(frame, 0);
            }

            return (r.ToString(), frame);
        }

        public void EnableAhead() => this.EnableDecodeAhead();

        public byte[]? Pixels(int frame)
        {
            bool ok = this.TryGetFrameBuffer(frame, 0, 0, out _, out _, out PixelBuffer buffer);
            try
            {
                return ok ? buffer.ToArray() : null;
            }
            finally
            {
                buffer.Dispose();
            }
        }

        public void Visible(bool visible) => this.SetVisible(visible);

        public byte[]? PixelsAt(int frame, int displayWidth, int displayHeight, out int width, out int height)
            => this.GetFramePixels(frame, displayWidth, displayHeight, out width, out height);

        public void SizeChanged() => this.InvalidateDecodeAhead();

        public AnimationState NativeState => GifPlayer.GetAnimationState(this.AnimationContext);

        public int Repeats => this.GetRepeatCount();
    }

    [Binding]
    public sealed class ControllerSteps
    {
        private TestController _controller = new TestController();

        internal GifAnimationControllerBase Controller => this._controller;

        [AfterScenario]
        public void Cleanup() => this._controller.Dispose();

        [Given("a controller with the sample GIF loaded")]
        public void Loaded()
        {
            var player = new GifPlayer();
            Assert.True(player.Load(Sample.Path));
            this._controller.Attach(player);
        }

        [Given("a controller with the sample GIF loaded but no context yet")]
        public void LoadedNoContext()
        {
            var player = new GifPlayer();
            Assert.True(player.Load(Sample.Path));
            this._controller.AttachLater(player);
        }

        private int _loaded;
        private int _failed;

        [Given("a controller loading the sample GIF with the worker held back")]
        public void LoadingHeld()
        {
            this._controller.Gate = new System.Threading.ManualResetEventSlim();
            this._controller.Load(Sample.Path, () => this._loaded++, _ => this._failed++);
            Assert.True(this._controller.Reached.Wait(TimeSpan.FromSeconds(10)), "the worker never reached the load");
        }

        [When("the worker finishes loading")]
        public void WorkerFinishes()
        {
            this._controller.Gate!.Set();
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (this._controller.Posted.Count == 0 && DateTime.UtcNow < deadline)
            {
                System.Threading.Thread.Sleep(5);
            }

            Assert.NotEmpty(this._controller.Posted);
        }

        [When("the UI thread runs the posted work")]
        public void RunPosted()
        {
            while (this._controller.Posted.Count > 0)
            {
                this._controller.Posted.Dequeue()();
            }
        }

        [Then("the load callback ran (\\d+) times?")]
        public void LoadedCount(int n) => Assert.Equal(n, this._loaded);

        [Then("the controller state is \"(\\w+)\"")]
        public void StateIs(string name) => Assert.Equal(name, this._controller.CurrentState);

        [Then("the controller raised Started (\\d+) times?")]
        public void StartedCount(int n) => Assert.Equal(n, this._controller.Started);

        [Then("the controller raised Completed (\\d+) times?")]
        public void CompletedCount(int n) => Assert.Equal(n, this._controller.Completed);

        [When("the animation completes")]
        public void Completes() => this._controller.Finish();

        private byte[][] _reference = Array.Empty<byte[]>();
        private readonly System.Collections.Generic.List<(int Frame, byte[]? Pixels)> _shown = new System.Collections.Generic.List<(int, byte[]?)>();

        [Given("a controller with the large GIF and decode-ahead")]
        public void LargeAhead()
        {
            var player = new GifPlayer();
            Assert.True(player.Load(DecodeAheadSteps.LargePath));
            this._controller.Attach(player);
            this._controller.EnableAhead();
            this._reference = DecodeAheadSteps.Reference(DecodeAheadSteps.LargePath);
        }

        private void Show(int frame) => this._shown.Add((frame, this._controller.Pixels(frame)));

        [When("I show frame (\\d+)")]
        public void ShowFrame(int frame) => this.Show(frame);

        [When("I go to frame (\\d+) and show it")]
        public void GoToAndShow(int frame)
        {
            this._controller.GoToFrame(frame);
            this.Show(frame);
        }

        [When("the controller plays through two loops")]
        public void TwoLoops()
        {
            int n = this._reference.Length;
            this._controller.Play();
            this.Show(0);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (this._shown.Count < (2 * n) + 1 && clock.Elapsed < TimeSpan.FromSeconds(20))
            {
                var (result, frame) = this._controller.Tick();
                if (result == "Frame")
                {
                    Assert.Equal(this._shown.Count % n, frame);
                    this.Show(frame);
                }

                System.Threading.Thread.Sleep(2);
            }

            Assert.Equal((2 * n) + 1, this._shown.Count);
        }

        [Then("every shown frame equals its synchronous decode")]
        public void ShownEqual()
        {
            Assert.NotEmpty(this._shown);
            foreach (var (frame, pixels) in this._shown)
            {
                Assert.NotNull(pixels);
                Assert.True(pixels!.AsSpan().SequenceEqual(this._reference[frame]), $"frame {frame} differs");
            }
        }

        [When("I rewind the controller")]
        public void Rewind() => this._controller.Rewind();

        [Then("the controller reports complete")]
        public void ReportsComplete() => Assert.True(this._controller.IsComplete);

        [Then("the controller does not report complete")]
        public void NotComplete() => Assert.False(this._controller.IsComplete);

        [When("I create the controller context")]
        public void CreateContext() => Assert.True(this._controller.Create());

        [When("I wait longer than the frame delay")]
        public void WaitFrame()
        {
            using var p = new GifPlayer();
            Assert.True(p.Load(Sample.Path));
            System.Threading.Thread.Sleep(p.GetFrameDelayMs(0) + 40);
        }

        [Then("a tick yields \"(\\w+)\"")]
        public void TickIs(string expected) => Assert.Equal(expected, this._controller.Tick().Result);

        [Then("the scaling filter is (\\w+)")]
        public void FilterIs(string name) => Assert.Equal(Enum.Parse<ScalingFilter>(name), this._controller.Filter);

        [Given("a controller without a player")]
        public void NoPlayer() => this._controller = new TestController();

        [When("I play the controller")]
        public void Play() => this._controller.Play();

        [When("I pause the controller")]
        public void Pause() => this._controller.Pause();

        [When("I hide the controller")]
        public void Hide() => this._controller.Visible(false);

        [When("I show the controller")]
        public void Show() => this._controller.Visible(true);

        [When("I stop the controller")]
        public void Stop() => this._controller.Stop();

        [When("I dispose the controller")]
        public void Dispose() => this._controller.Dispose();

        [When("I set the controller repeat behavior to \"(.*)\"")]
        public void Repeat(string text) => this._controller.SetRepeatBehavior(text);

        [When("I set the controller scaling filter to (\\w+)")]
        public void Filter(string name) => this._controller.SetScalingFilter(Enum.Parse<ScalingFilter>(name));

        [Then("the controller is playing")]
        public void IsPlaying() => Assert.Equal(1, this._controller.NativeState.IsPlaying);

        [Then("the controller is not playing")]
        public void IsNotPlaying() => Assert.Equal(0, this._controller.NativeState.IsPlaying);

        [Then("the controller repeat count follows the GIF metadata")]
        public void FollowsMetadata()
        {
            using var player = new GifPlayer();
            Assert.True(player.Load(Sample.Path));
            Assert.Equal(player.IsLooping ? -1 : 1, this._controller.Repeats);
        }

        [Then("the controller repeat count is (-?\\d+)")]
        public void Count(int n) => Assert.Equal(n, this._controller.Repeats);
    }
}
