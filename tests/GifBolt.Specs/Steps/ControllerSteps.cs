// SPDX-License-Identifier: MIT
using System;
using Reqnroll;
using Xunit;

namespace GifBolt.Specs
{
    /// <summary>Exposes the protected API of the controller base for tests.</summary>
    internal sealed class TestController : GifAnimationControllerBase
    {
        public void Attach(GifPlayer player, string? repeat = null)
        {
            this.Player = player;
            this.AnimationContext = GifPlayer.CreateAnimationContext(player, repeat);
        }

        public AnimationState State => GifPlayer.GetAnimationState(this.AnimationContext);

        public int Repeats => this.GetRepeatCount();
    }

    [Binding]
    public sealed class ControllerSteps
    {
        private TestController _controller = new TestController();

        [AfterScenario]
        public void Cleanup() => this._controller.Dispose();

        [Given("a controller with the sample GIF loaded")]
        public void Loaded()
        {
            var player = new GifPlayer();
            Assert.True(player.Load(Sample.Path));
            this._controller.Attach(player);
        }

        [Given("a controller without a player")]
        public void NoPlayer() => this._controller = new TestController();

        [When("I play the controller")]
        public void Play() => this._controller.Play();

        [When("I pause the controller")]
        public void Pause() => this._controller.Pause();

        [When("I stop the controller")]
        public void Stop() => this._controller.Stop();

        [When("I dispose the controller")]
        public void Dispose() => this._controller.Dispose();

        [When("I set the controller repeat behavior to \"(.*)\"")]
        public void Repeat(string text) => this._controller.SetRepeatBehavior(text);

        [When("I set the controller scaling filter to (\\w+)")]
        public void Filter(string name) => this._controller.SetScalingFilter(Enum.Parse<ScalingFilter>(name));

        [Then("the controller is playing")]
        public void IsPlaying() => Assert.Equal(1, this._controller.State.IsPlaying);

        [Then("the controller is not playing")]
        public void IsNotPlaying() => Assert.Equal(0, this._controller.State.IsPlaying);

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
