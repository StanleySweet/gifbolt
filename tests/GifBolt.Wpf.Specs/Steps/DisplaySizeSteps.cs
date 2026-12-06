// SPDX-License-Identifier: MIT
using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Reqnroll;
using Xunit;
using XamlAnimatedGif;

namespace GifBolt.Wpf.Specs
{
    [Binding]
    public sealed class DisplaySizeSteps
    {
        private static readonly string LargeGif = Path.Combine(AppContext.BaseDirectory, "assets", "large.gif");

        private Window? _window;
        private Image? _image;

        [AfterScenario("displaysize")]
        public void Cleanup() => Ui.Invoke(() =>
        {
            if (this._image != null)
            {
                AnimationBehavior.SetSourceUri(this._image, null);
            }

            this._window?.Close();
        });

        [Given("a (\\d+) x (\\d+) image showing the large GIF")]
        public void Showing(int w, int h) => this.Show(w, h, Stretch.Uniform, true);

        [Given("a (\\d+) x (\\d+) image with Stretch None showing the large GIF")]
        public void StretchNone(int w, int h) => this.Show(w, h, Stretch.None, true);

        [Given("a (\\d+) x (\\d+) image with DownscaleToDisplay off showing the large GIF")]
        public void NoDownscale(int w, int h) => this.Show(w, h, Stretch.Uniform, false);

        private void Show(int w, int h, Stretch stretch, bool downscale)
        {
            Ui.Invoke(() =>
            {
                this._image = new Image { Width = w, Height = h, Stretch = stretch };
                AnimationBehavior.SetDownscaleToDisplay(this._image, downscale);
                this._window = new Window
                {
                    Content = new StackPanel { Children = { this._image } },
                    Left = -10000,
                    Top = -10000,
                    Width = 1000,
                    Height = 1000,
                    ShowInTaskbar = false,
                    ShowActivated = false,
                };
                this._window.Show();
                AnimationBehavior.SetSourceUri(this._image, new Uri(LargeGif));
            });
            Assert.True(Ui.WaitFor(() => AnimationBehavior.GetAnimator(this._image!) != null && this._image!.Source != null), "not loaded");

            // The first layout pass and the debounce settle.
            Ui.WaitFor(() => false, 500);
        }

        [When("DownscaleToDisplay is turned off")]
        public void TurnOff() => Ui.Invoke(() => AnimationBehavior.SetDownscaleToDisplay(this._image!, false));

        [When("DownscaleToDisplay is turned on")]
        public void TurnOn() => Ui.Invoke(() => AnimationBehavior.SetDownscaleToDisplay(this._image!, true));

        [When("the image is resized to (\\d+) x (\\d+)")]
        public void Resize(int w, int h) => Ui.Invoke(() =>
        {
            this._image!.Width = w;
            this._image.Height = h;
        });

        // The expected size is in device pixels: a layout size times the display scale, capped at the GIF's.
        private (int W, int H) Expected(int w, int h) => Ui.Invoke(() =>
        {
            DpiScale dpi = VisualTreeHelper.GetDpi(this._image!);
            return (Math.Min(500, (int)Math.Round(w * dpi.DpiScaleX)), Math.Min(500, (int)Math.Round(h * dpi.DpiScaleY)));
        });

        private (int W, int H) Size() => Ui.Invoke(() =>
        {
            var bitmap = (BitmapSource)this._image!.Source;
            return (bitmap.PixelWidth, bitmap.PixelHeight);
        });

        [Then("the bitmap is (\\d+) x (\\d+) device pixels")]
        public void BitmapIs(int w, int h)
        {
            var expected = this.Expected(w, h);
            Assert.True(Ui.WaitFor(() =>
            {
                var bitmap = (BitmapSource)this._image!.Source;
                return (bitmap.PixelWidth, bitmap.PixelHeight) == expected;
            }, 3000), $"bitmap is {this.Size()}, expected {expected}");
        }

        [Then("the bitmap stays (\\d+) x (\\d+) device pixels")]
        public void BitmapStays(int w, int h)
        {
            Ui.WaitFor(() => false, 500);
            Assert.Equal(this.Expected(w, h), this.Size());
        }

        [Then("the bitmap still lays out at the size of the GIF")]
        public void LaysOut() => Assert.True(Ui.Invoke(() =>
        {
            var bitmap = (BitmapSource)this._image!.Source;
            return Math.Abs(bitmap.Width - 500) < 0.5 && Math.Abs(bitmap.Height - 500) < 0.5;
        }));

        [Then("the animation advances past frame (\\d+)")]
        public void Advances(int frame) => Assert.True(
            Ui.WaitFor(() => AnimationBehavior.GetAnimator(this._image!)!.CurrentFrameIndex > frame, 8000), "never advanced");
    }
}
