// SPDX-License-Identifier: MIT
using System;
using System.IO;
using Avalonia.Controls;
using Reqnroll;
using Xunit;

namespace GifBolt.Avalonia.Specs
{
    [Binding]
    public sealed class BehaviorSteps
    {
        private static readonly string SampleGif = Path.Combine(AppContext.BaseDirectory, "assets", "sample.gif");

        private Image? _image;

        [AfterScenario]
        public void Cleanup() => Ui.Invoke(() =>
        {
            if (this._image != null)
            {
                AnimationBehavior.SetSourceUri(this._image, null);
            }
        });

        [Given("an image")]
        public void NewImage() => Ui.Invoke(() => this._image = new Image { Width = 64, Height = 64 });

        [Given("AutoStart is set to false")]
        public void AutoStartOff() => Ui.Invoke(() => AnimationBehavior.SetAutoStart(this._image!, false));


        [When("I set the source to the sample GIF")]
        public void SetSample() => this.SetAndAwaitBitmap(() => AnimationBehavior.SetSourceUri(this._image!, SampleGif));

        [When("I set the source to a file that does not exist")]
        public void SetMissing()
        {
            bool set = false;
            Ui.WaitFor(() =>
            {
                if (!set)
                {
                    set = true;
                    AnimationBehavior.SetSourceUri(this._image!, Path.Combine(AppContext.BaseDirectory, "nope.gif"));
                }

                return false;
            }, 500);
        }

        [When("I set the source to a stream of the sample GIF")]
        public void SetStream() => this.SetAndAwaitBitmap(() => AnimationBehavior.SetSourceStream(this._image!, new MemoryStream(File.ReadAllBytes(SampleGif))));

        [When("I clear the source")]
        public void Clear() => Ui.Invoke(() => AnimationBehavior.SetSourceUri(this._image!, null));

        // The GIF decodes on a worker thread that needs the Avalonia services, which the headless session
        // only provides while a dispatch is running: set the source and wait for the bitmap in one dispatch.
        private void SetAndAwaitBitmap(Action set)
        {
            bool started = false;
            Ui.WaitFor(() =>
            {
                if (!started)
                {
                    started = true;
                    set();
                }

                return this._image!.Source != null;
            });
        }

        [Then("AutoStart is true")]
        public void AutoStartTrue() => Assert.True(Ui.Invoke(() => AnimationBehavior.GetAutoStart(this._image!)));

        [Then("the repeat behavior is \"(.*)\"")]
        public void RepeatIs(string value) => Assert.Equal(value, Ui.Invoke(() => AnimationBehavior.GetRepeatBehavior(this._image!)));

        [Then("there is no controller")]
        public void NoController() => Assert.True(Ui.WaitFor(() => AnimationBehavior.GetAnimationController(this._image!) == null), "controller still attached");

        [Then("a controller appears")]
        [When("a controller appears")]
        public void ControllerAppears() => Assert.True(Ui.WaitFor(() => AnimationBehavior.GetAnimationController(this._image!) != null), "no controller");

        [Then("the controller has more than (\\d+) frame")]
        public void Frames(int n) => Assert.True(Ui.WaitFor(() => AnimationBehavior.GetAnimationController(this._image!)!.FrameCount > n), "frames not loaded");

        [Then("the image shows a bitmap")]
        public void Bitmap() => Assert.True(Ui.WaitFor(() => this._image!.Source != null), "no bitmap");

        [Then("the animation is playing")]
        public void Playing() => Assert.True(Ui.WaitFor(() => AnimationBehavior.GetAnimationController(this._image!)?.IsPlaying == true), "not playing");

        [Then("the animation is not playing")]
        public void NotPlaying()
        {
            System.Threading.Thread.Sleep(500);
            Assert.True(Ui.Invoke(() => AnimationBehavior.GetAnimationController(this._image!)?.IsPlaying != true));
        }
    }
}
