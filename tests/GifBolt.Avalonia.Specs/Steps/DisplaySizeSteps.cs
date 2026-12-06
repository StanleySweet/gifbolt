// SPDX-License-Identifier: MIT
using System;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Reqnroll;
using Xunit;

namespace GifBolt.Avalonia.Specs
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
            this._window = null;
        });

        [Given("a (\\d+) x (\\d+) image showing the large GIF")]
        public void Showing(int w, int h) => this.Show(w, h, Stretch.Uniform, true);

        [Given("a (\\d+) x (\\d+) image with Stretch None showing the large GIF")]
        public void StretchNone(int w, int h) => this.Show(w, h, Stretch.None, true);

        [Given("a (\\d+) x (\\d+) image with DownscaleToDisplay off showing the large GIF")]
        public void NoDownscale(int w, int h) => this.Show(w, h, Stretch.Uniform, false);

        private void Show(int w, int h, Stretch stretch, bool downscale)
        {
            bool started = false;
            Ui.WaitFor(() =>
            {
                if (!started)
                {
                    started = true;
                    this._image = new Image { Width = w, Height = h, Stretch = stretch };
                    AnimationBehavior.SetDownscaleToDisplay(this._image, downscale);
                    this._window = new Window { Width = 1000, Height = 1000, Content = new StackPanel { Children = { this._image } } };
                    this._window.Show();
                    this._window.UpdateLayout();
                    AnimationBehavior.SetSourceUri(this._image, LargeGif);
                }

                return this._image!.Source != null && AnimationBehavior.GetAnimationController(this._image)?.FrameCount > 0;
            });
            Ui.WaitFor(() => false, 400);
        }

        [When("the image is resized to (\\d+) x (\\d+)")]
        public void Resize(int w, int h) => Ui.Invoke(() =>
        {
            this._image!.Width = w;
            this._image.Height = h;
            this._window!.UpdateLayout();
        });

        private PixelSize Size() => ((Bitmap)this._image!.Source!).PixelSize;

        [Then("the bitmap is (\\d+) x (\\d+) pixels")]
        public void BitmapIs(int w, int h) =>
            Assert.True(Ui.WaitFor(() => this.Size() == new PixelSize(w, h), 3000), $"bitmap is {Ui.Invoke(this.Size)}");

        [Then("the bitmap stays (\\d+) x (\\d+) pixels")]
        public void BitmapStays(int w, int h)
        {
            Ui.WaitFor(() => false, 500);
            Assert.Equal(new PixelSize(w, h), Ui.Invoke(this.Size));
        }
    }
}
