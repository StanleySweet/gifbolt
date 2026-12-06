// SPDX-License-Identifier: MIT
using System;
using System.Linq;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Reqnroll;
using Xunit;
using XamlAnimatedGif;

namespace GifBolt.Wpf.Specs
{
    [Binding]
    public sealed class BehaviorSteps
    {
        private static readonly string SampleGif = Path.Combine(AppContext.BaseDirectory, "assets", "sample.gif");

        private readonly ConcurrentQueue<string> _events = new ConcurrentQueue<string>();
        private Window? _window;
        private Image? _image;
        private ScrollViewer? _viewer;
        private AnimationErrorKind? _errorKind;
        private int _frameChanges;
        private string? _lastError;

        [AfterScenario]
        public void Cleanup()
        {
            Ui.Invoke(() =>
            {
                if (this._image != null)
                {
                    AnimationBehavior.SetSourceUri(this._image, null);
                }

                this._window?.Close();
            });
        }

        [Given("an image in a window")]
        public void ImageInWindow()
        {
            Ui.Invoke(() =>
            {
                this._image = new Image { Width = 64, Height = 64 };
                this._window = new Window
                {
                    Content = this._image,
                    Left = -10000,
                    Top = -10000,
                    Width = 100,
                    Height = 100,
                    ShowInTaskbar = false,
                    ShowActivated = false,
                };
                AnimationBehavior.AddLoadedHandler(this._image, (s, e) => this._events.Enqueue("Loaded"));
                AnimationBehavior.AddAnimationStartedHandler(this._image, (d, e) => this._events.Enqueue("Started"));
                AnimationBehavior.AddAnimationCompletedHandler(this._image, (d, e) => this._events.Enqueue("Completed"));
                AnimationBehavior.AddErrorHandler(this._image, (d, e) =>
                {
                    this._errorKind = e.Kind;
                    this._lastError = e.Exception?.ToString();
                    this._events.Enqueue("Error");
                });
                this._window.Show();
            });
        }

        [Given("an image far down in a scroll viewer")]
        public void ImageInScrollViewer()
        {
            Ui.Invoke(() =>
            {
                this._image = new Image { Width = 64, Height = 64, Margin = new Thickness(0, 1000, 0, 1000) };
                this._viewer = new ScrollViewer { Content = this._image, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden };
                this._window = new Window
                {
                    Content = this._viewer,
                    Left = -10000,
                    Top = -10000,
                    Width = 200,
                    Height = 200,
                    ShowInTaskbar = false,
                    ShowActivated = false,
                };
                this._window.Show();
                this._window.UpdateLayout();
            });
        }

        [When("I scroll the viewer to the image")]
        public void ScrollToImage() => Ui.Invoke(() => this._viewer!.ScrollToVerticalOffset(1000));

        [When("I scroll the viewer to the top")]
        public void ScrollToTop() => Ui.Invoke(() => this._viewer!.ScrollToVerticalOffset(0));

        [Given("AutoStart is set to false")]
        public void AutoStartOff() => Ui.Invoke(() => AnimationBehavior.SetAutoStart(this._image!, false));

        [Given("the repeat behavior is set to \"(.*)\"")]
        public void Repeat(string text)
            => Ui.Invoke(() => AnimationBehavior.SetRepeatBehavior(this._image!, (RepeatBehavior)new RepeatBehaviorConverter().ConvertFromInvariantString(text)!));

        [When("I set the source to the sample GIF")]
        public void SetSample() => Ui.Invoke(() => AnimationBehavior.SetSourceUri(this._image!, new Uri(SampleGif)));

        [When("I set the source to a file that does not exist")]
        public void SetMissing() => Ui.Invoke(() => AnimationBehavior.SetSourceUri(this._image!, new Uri(Path.Combine(AppContext.BaseDirectory, "missing.gif"))));

        [When("I set the source stream to the sample GIF")]
        public void SetStream() => Ui.Invoke(() => AnimationBehavior.SetSourceStream(this._image!, new MemoryStream(File.ReadAllBytes(SampleGif))));

        [When("I set the source stream to a PNG")]
        public void SetPng()
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null, new byte[16], 8)));
            var memory = new MemoryStream();
            encoder.Save(memory);
            memory.Position = 0;
            Ui.Invoke(() => AnimationBehavior.SetSourceStream(this._image!, memory));
        }

        [When("I clear the source")]
        public void Clear() => Ui.Invoke(() => AnimationBehavior.SetSourceUri(this._image!, null));

        [When("I play the animator")]
        public void Play() => Ui.Invoke(() => AnimationBehavior.GetAnimator(this._image!)!.Play());

        [When("I pause the animator")]
        public void Pause() => Ui.Invoke(() => AnimationBehavior.GetAnimator(this._image!)!.Pause());

        [When("I rewind the animator")]
        public void Rewind() => Ui.Invoke(() => AnimationBehavior.GetAnimator(this._image!)!.Rewind());

        [When("I set the animator frame to (\\d+)")]
        public void GoTo(int frame) => Ui.Invoke(() => AnimationBehavior.GetAnimator(this._image!)!.CurrentFrameIndex = frame);

        [Then("AutoStart is true")]
        public void AutoStartTrue() => Assert.True(Ui.Invoke(() => AnimationBehavior.GetAutoStart(this._image!)));

        [Then("CacheFramesInMemory is false")]
        public void CacheFalse() => Assert.False(Ui.Invoke(() => AnimationBehavior.GetCacheFramesInMemory(this._image!)));

        [Then("AnimateInDesignMode is false")]
        public void DesignFalse() => Assert.False(Ui.Invoke(() => AnimationBehavior.GetAnimateInDesignMode(this._image!)));

        [Then("the repeat behavior is the default")]
        public void RepeatDefault() => Assert.Equal(default(RepeatBehavior), Ui.Invoke(() => AnimationBehavior.GetRepeatBehavior(this._image!)));

        [Then("there is no animator")]
        public void NoAnimator() => Assert.Null(Ui.Invoke(() => AnimationBehavior.GetAnimator(this._image!)));

        [Then("the Loaded event is raised")]
        [When("the Loaded event is raised")]
        public void Loaded() => Assert.True(this.WaitForEvent("Loaded"), "Loaded event not raised");

        [Then("the AnimationStarted event is raised")]
        public void Started() => Assert.True(this.WaitForEvent("Started"), "AnimationStarted not raised");

        [Then("the AnimationCompleted event is raised")]
        public void Completed() => Assert.True(this.WaitForEvent("Completed"), "AnimationCompleted not raised");

        [Then("the Error event is raised for loading")]
        public void ErrorRaised()
        {
            Assert.True(this.WaitForEvent("Error"), "Error event not raised");
            Assert.Equal(AnimationErrorKind.Loading, this._errorKind);
        }

        [Then("the animator has more than (\\d+) frame")]
        public void Frames(int n)
        {
            Assert.True(Ui.WaitFor(() => AnimationBehavior.GetAnimator(this._image!) != null), "no animator");
            Assert.True(Ui.Invoke(() => AnimationBehavior.GetAnimator(this._image!)!.FrameCount) > n);
        }

        [Then("the animation is playing")]
        public void IsPlaying() => Assert.True(Ui.WaitFor(() => AnimationBehavior.GetAnimator(this._image!)?.IsPaused == false), "not playing");

        [Then("the animation is paused")]
        public void IsPaused() => Assert.True(Ui.WaitFor(() => AnimationBehavior.GetAnimator(this._image!)?.IsPaused == true), "not paused");

        [Then("the animation is complete")]
        public void IsComplete() => Assert.True(Ui.WaitFor(() => AnimationBehavior.GetAnimator(this._image!)?.IsComplete == true), "not complete");

        [Then("the current frame changes")]
        [When("the current frame changes")]
        public void FrameChanges()
        {
            Assert.True(Ui.WaitFor(() => AnimationBehavior.GetAnimator(this._image!) != null), "no animator");
            Ui.Invoke(() =>
            {
                var animator = AnimationBehavior.GetAnimator(this._image!)!;
                animator.CurrentFrameChanged += (s, e) => this._frameChanges++;
            });
            Assert.True(Ui.WaitFor(() => this._frameChanges >= 2, 10000), "frame never changed");
        }

        [Then("the current frame index is (\\d+)")]
        public void FrameIndex(int index) => Assert.Equal(index, Ui.Invoke(() => AnimationBehavior.GetAnimator(this._image!)!.CurrentFrameIndex));

        [Then("the image shows a static picture")]
        public void Static() => Assert.NotNull(Ui.Invoke(() => this._image!.Source));

        private bool WaitForEvent(string name)
        {
            bool ok = Ui.WaitFor(() => Array.IndexOf(this._events.ToArray(), name) >= 0);
            if (!ok)
            {
                throw new Xunit.Sdk.XunitException($"waiting for {name}; events=[{string.Join(",", this._events)}] error={this._lastError}");
            }

            return ok;
        }
    }
}
