// SPDX-License-Identifier: MIT
using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Reqnroll;
using Xunit;

namespace GifBolt.Avalonia.Specs
{
    [Binding]
    public sealed class OffScreenSteps
    {
        private static readonly string SampleGif = Path.Combine(AppContext.BaseDirectory, "assets", "sample.gif");

        private Window? _window;
        private ScrollViewer? _scroll;
        private Image? _image;
        private double _imageTop;

        [AfterScenario]
        public void Cleanup() => Ui.Invoke(() =>
        {
            if (this._image != null)
            {
                AnimationBehavior.SetSourceUri(this._image, null);
            }

            this._window?.Close();
            this._window = null;
        });

        [Given("a GIF image (\\d+) pixels down in a scroll viewer")]
        public void ImageInScroll(int top)
        {
            this._imageTop = top;
            bool started = false;
            Ui.WaitFor(() =>
            {
                if (!started)
                {
                    started = true;
                    this._image = new Image { Width = 64, Height = 64 };
                    var panel = new StackPanel();
                    panel.Children.Add(new Border { Height = top });
                    panel.Children.Add(this._image);
                    panel.Children.Add(new Border { Height = 2000 });
                    this._scroll = new ScrollViewer { Content = panel };
                    this._window = new Window { Width = 300, Height = 300, Content = this._scroll };
                    this._window.Show();
                    AnimationBehavior.SetSourceUri(this._image, SampleGif);
                }

                return AnimationBehavior.GetAnimationController(this._image!)?.FrameCount > 0;
            });

            // Let the load finish, the first layout pass run and AutoStart settle.
            Ui.WaitFor(() => false, 500);
        }

        [When("I scroll to the image")]
        public void ScrollTo() => Ui.Invoke(() => this._scroll!.Offset = new Vector(0, this._imageTop - 100));

        [When("I scroll back to the top")]
        public void ScrollTop() => Ui.Invoke(() => this._scroll!.Offset = default);

        [When("I minimize the window")]
        public void Minimize() => Ui.Invoke(() => this._window!.WindowState = WindowState.Minimized);

        [When("I restore the window")]
        public void Restore() => Ui.Invoke(() => this._window!.WindowState = WindowState.Normal);

        [When("I pause the animation")]
        public void Pause() => Ui.Invoke(() => AnimationBehavior.GetAnimationController(this._image!)!.Pause());

        [When("I play the animation")]
        public void Play() => Ui.Invoke(() => AnimationBehavior.GetAnimationController(this._image!)!.Play());

        [Then("the animation resumes")]
        [When("the animation resumes")]
        public void Resumes() => Assert.True(Ui.WaitFor(() => this.Playing()), "not playing");

        // Events and layout need a moment; the state must hold for 600 ms before it counts as settled.
        [Then("the animation is suspended")]
        public void Suspended()
        {
            Assert.True(Ui.WaitFor(() => !this.Playing()), "still playing");
            Assert.False(Ui.WaitFor(() => this.Playing(), 600), "started playing again");
        }

        [Then("the animation stays paused")]
        public void StaysPaused()
        {
            Assert.False(Ui.WaitFor(() => this.Playing(), 800), "resumed after a user pause");
        }

        private bool Playing() => AnimationBehavior.GetAnimationController(this._image!)?.IsPlaying == true;
    }
}
