// <copyright file="AnimationBehavior.cs" company="GifBolt Contributors">
// Copyright (c) 2026 GifBolt Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

using System;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using GifBolt;
using GifBolt.Wpf;

[assembly: XmlnsDefinition("https://github.com/XamlAnimatedGif/XamlAnimatedGif", "XamlAnimatedGif")]
[assembly: XmlnsDefinition("https://github.com/XamlAnimatedGif/XamlAnimatedGif", "GifBolt.Wpf")]
[assembly: XmlnsDefinition("https://github.com/StanleySweet/gifbolt", "XamlAnimatedGif")]
[assembly: XmlnsDefinition("https://github.com/StanleySweet/gifbolt", "GifBolt.Wpf")]
[assembly: XmlnsPrefix("https://github.com/XamlAnimatedGif/XamlAnimatedGif", "gif")]

namespace XamlAnimatedGif
{
    /// <summary>
    /// Attached properties and events that animate GIFs on a standard WPF <see cref="Image"/>.
    /// Source compatible with XamlAnimatedGif: same names, types and defaults, plus
    /// <see cref="RenderModeProperty"/>, <see cref="ScalingFilterProperty"/> and <see cref="FpsTextProperty"/>.
    /// </summary>
    public static class AnimationBehavior
    {
        /// <summary>Gets the GIF source: a pack, http(s) or file Uri, or a relative path.</summary>
        /// <param name="image">The image.</param>
        /// <returns>The source Uri.</returns>
        [AttachedPropertyBrowsableForType(typeof(Image))]
        public static Uri? GetSourceUri(Image image) => (Uri?)image.GetValue(SourceUriProperty);

        /// <summary>Sets the GIF source.</summary>
        /// <param name="image">The image.</param>
        /// <param name="value">The source Uri.</param>
        public static void SetSourceUri(Image image, Uri? value) => image.SetValue(SourceUriProperty, value);

        /// <summary>Identifies the SourceUri attached property.</summary>
        public static readonly DependencyProperty SourceUriProperty =
            DependencyProperty.RegisterAttached("SourceUri", typeof(Uri), typeof(AnimationBehavior), new PropertyMetadata(null, SourceChanged));

        /// <summary>Gets the stream the GIF is read from.</summary>
        /// <param name="obj">The image.</param>
        /// <returns>The stream.</returns>
        [AttachedPropertyBrowsableForType(typeof(Image))]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public static Stream? GetSourceStream(DependencyObject obj) => (Stream?)obj.GetValue(SourceStreamProperty);

        /// <summary>Sets the stream the GIF is read from.</summary>
        /// <param name="obj">The image.</param>
        /// <param name="value">The stream.</param>
        public static void SetSourceStream(DependencyObject obj, Stream? value) => obj.SetValue(SourceStreamProperty, value);

        /// <summary>Identifies the SourceStream attached property.</summary>
        public static readonly DependencyProperty SourceStreamProperty =
            DependencyProperty.RegisterAttached("SourceStream", typeof(Stream), typeof(AnimationBehavior), new PropertyMetadata(null, SourceChanged));

        /// <summary>Gets how often the animation repeats; the default uses the GIF's own loop count.</summary>
        /// <param name="obj">The image.</param>
        /// <returns>The repeat behavior.</returns>
        [AttachedPropertyBrowsableForType(typeof(Image))]
        public static RepeatBehavior GetRepeatBehavior(DependencyObject obj) => (RepeatBehavior)obj.GetValue(RepeatBehaviorProperty);

        /// <summary>Sets how often the animation repeats.</summary>
        /// <param name="obj">The image.</param>
        /// <param name="value">The repeat behavior, for example <c>3x</c>, <c>Forever</c> or <c>0:0:5</c>.</param>
        public static void SetRepeatBehavior(DependencyObject obj, RepeatBehavior value) => obj.SetValue(RepeatBehaviorProperty, value);

        /// <summary>Identifies the RepeatBehavior attached property.</summary>
        public static readonly DependencyProperty RepeatBehaviorProperty =
            DependencyProperty.RegisterAttached("RepeatBehavior", typeof(RepeatBehavior), typeof(AnimationBehavior), new PropertyMetadata(default(RepeatBehavior), RepeatBehaviorChanged));

        /// <summary>Gets whether every decoded frame is kept in memory.</summary>
        /// <param name="element">The image.</param>
        /// <returns>true to cache all frames.</returns>
        public static bool GetCacheFramesInMemory(DependencyObject element) => (bool)element.GetValue(CacheFramesInMemoryProperty);

        /// <summary>Sets whether every decoded frame is kept in memory.</summary>
        /// <param name="element">The image.</param>
        /// <param name="value">true to cache all frames.</param>
        public static void SetCacheFramesInMemory(DependencyObject element, bool value) => element.SetValue(CacheFramesInMemoryProperty, value);

        /// <summary>Identifies the CacheFramesInMemory attached property.</summary>
        public static readonly DependencyProperty CacheFramesInMemoryProperty =
            DependencyProperty.RegisterAttached("CacheFramesInMemory", typeof(bool), typeof(AnimationBehavior), new PropertyMetadata(false, SourceChanged));

        /// <summary>Gets whether the animation starts when it is loaded.</summary>
        /// <param name="obj">The image.</param>
        /// <returns>true to start automatically.</returns>
        public static bool GetAutoStart(DependencyObject obj) => (bool)obj.GetValue(AutoStartProperty);

        /// <summary>Sets whether the animation starts when it is loaded.</summary>
        /// <param name="obj">The image.</param>
        /// <param name="value">true to start automatically.</param>
        public static void SetAutoStart(DependencyObject obj, bool value) => obj.SetValue(AutoStartProperty, value);

        /// <summary>Identifies the AutoStart attached property.</summary>
        public static readonly DependencyProperty AutoStartProperty =
            DependencyProperty.RegisterAttached("AutoStart", typeof(bool), typeof(AnimationBehavior), new PropertyMetadata(true));

        /// <summary>Gets whether the animation also runs in the designer.</summary>
        /// <param name="obj">The image.</param>
        /// <returns>true to animate in design mode.</returns>
        public static bool GetAnimateInDesignMode(DependencyObject obj) => (bool)obj.GetValue(AnimateInDesignModeProperty);

        /// <summary>Sets whether the animation also runs in the designer.</summary>
        /// <param name="obj">The image.</param>
        /// <param name="value">true to animate in design mode.</param>
        public static void SetAnimateInDesignMode(DependencyObject obj, bool value) => obj.SetValue(AnimateInDesignModeProperty, value);

        /// <summary>Identifies the AnimateInDesignMode attached property.</summary>
        public static readonly DependencyProperty AnimateInDesignModeProperty =
            DependencyProperty.RegisterAttached("AnimateInDesignMode", typeof(bool), typeof(AnimationBehavior), new PropertyMetadata(false, SourceChanged));

        /// <summary>Gets the folder where downloaded GIFs are cached.</summary>
        /// <returns>The folder, or null when caching is off.</returns>
        public static string? GetDownloadCacheLocation() => GifSourceLoader.DownloadCacheLocation;

        /// <summary>Sets the folder where downloaded GIFs are cached.</summary>
        /// <param name="value">The folder; null turns caching off.</param>
        public static void SetDownloadCacheLocation(string? value) => GifSourceLoader.DownloadCacheLocation = value;

        /// <summary>Gets the object that controls the animation of an image, or null while none is loaded.</summary>
        /// <param name="obj">The image.</param>
        /// <returns>The animator.</returns>
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public static Animator? GetAnimator(DependencyObject obj) => (Animator?)obj.GetValue(AnimatorProperty);

        private static void SetAnimator(DependencyObject obj, Animator? value) => obj.SetValue(AnimatorProperty, value);

        /// <summary>Identifies the Animator attached property.</summary>
        public static readonly DependencyProperty AnimatorProperty =
            DependencyProperty.RegisterAttached("Animator", typeof(Animator), typeof(AnimationBehavior), new PropertyMetadata(null));

        /// <summary>Gets how frames are drawn: software bitmap or GPU surface.</summary>
        /// <param name="image">The image.</param>
        /// <returns>The render mode.</returns>
        public static GifRenderMode GetRenderMode(Image image) => (GifRenderMode)image.GetValue(RenderModeProperty);

        /// <summary>Sets how frames are drawn.</summary>
        /// <param name="image">The image.</param>
        /// <param name="value">The render mode.</param>
        public static void SetRenderMode(Image image, GifRenderMode value) => image.SetValue(RenderModeProperty, value);

        /// <summary>Identifies the RenderMode attached property.</summary>
        public static readonly DependencyProperty RenderModeProperty =
            DependencyProperty.RegisterAttached("RenderMode", typeof(GifRenderMode), typeof(AnimationBehavior), new PropertyMetadata(GifRenderMode.WriteableBitmap, SourceChanged));

        /// <summary>Gets the filter used when frames are resized.</summary>
        /// <param name="image">The image.</param>
        /// <returns>The scaling filter.</returns>
        public static ScalingFilter GetScalingFilter(Image image) => (ScalingFilter)image.GetValue(ScalingFilterProperty);

        /// <summary>Sets the filter used when frames are resized.</summary>
        /// <param name="image">The image.</param>
        /// <param name="value">The scaling filter.</param>
        public static void SetScalingFilter(Image image, ScalingFilter value) => image.SetValue(ScalingFilterProperty, value);

        /// <summary>Identifies the ScalingFilter attached property.</summary>
        public static readonly DependencyProperty ScalingFilterProperty =
            DependencyProperty.RegisterAttached("ScalingFilter", typeof(ScalingFilter), typeof(AnimationBehavior), new PropertyMetadata(ScalingFilter.None, ScalingFilterChanged));

        /// <summary>Gets whether frames are decoded at the size the image is shown at when that is smaller than the GIF.</summary>
        /// <param name="image">The image.</param>
        /// <returns>true (the default) to shrink; false to always keep the GIF's own size.</returns>
        public static bool GetDownscaleToDisplay(Image image) => (bool)image.GetValue(DownscaleToDisplayProperty);

        /// <summary>
        /// Sets whether frames are decoded at the size the image is shown at when that is smaller than the GIF
        /// (a 500 px GIF in a 100 px thumbnail then costs a 100 px bitmap). Only used while no scaling filter is set,
        /// and only when <c>Stretch</c> is not <c>None</c>. The GIF is never enlarged.
        /// </summary>
        /// <param name="image">The image.</param>
        /// <param name="value">true to shrink, false to keep the GIF's own size.</param>
        public static void SetDownscaleToDisplay(Image image, bool value) => image.SetValue(DownscaleToDisplayProperty, value);

        /// <summary>Identifies the DownscaleToDisplay attached property.</summary>
        public static readonly DependencyProperty DownscaleToDisplayProperty =
            DependencyProperty.RegisterAttached("DownscaleToDisplay", typeof(bool), typeof(AnimationBehavior), new PropertyMetadata(true, DownscaleToDisplayChanged));

        /// <summary>Gets the FPS diagnostics line, updated about once per second while playing.</summary>
        /// <param name="image">The image.</param>
        /// <returns>The text.</returns>
        public static string? GetFpsText(Image image) => (string?)image.GetValue(FpsTextProperty);

        /// <summary>Sets the FPS diagnostics line.</summary>
        /// <param name="image">The image.</param>
        /// <param name="value">The text.</param>
        public static void SetFpsText(Image image, string? value) => image.SetValue(FpsTextProperty, value);

        /// <summary>Identifies the FpsText attached property.</summary>
        public static readonly DependencyProperty FpsTextProperty =
            DependencyProperty.RegisterAttached("FpsText", typeof(string), typeof(AnimationBehavior), new PropertyMetadata("FPS: --"));

        /// <summary>Identifies the Error routed event.</summary>
        public static readonly RoutedEvent ErrorEvent =
            EventManager.RegisterRoutedEvent("Error", RoutingStrategy.Bubble, typeof(AnimationErrorEventHandler), typeof(AnimationBehavior));

        /// <summary>Adds a handler for the Error event.</summary>
        /// <param name="d">The element.</param>
        /// <param name="handler">The handler.</param>
        public static void AddErrorHandler(DependencyObject d, AnimationErrorEventHandler handler) => (d as UIElement)?.AddHandler(ErrorEvent, handler);

        /// <summary>Removes a handler for the Error event.</summary>
        /// <param name="d">The element.</param>
        /// <param name="handler">The handler.</param>
        public static void RemoveErrorHandler(DependencyObject d, AnimationErrorEventHandler handler) => (d as UIElement)?.RemoveHandler(ErrorEvent, handler);

        /// <summary>Identifies the DownloadProgress routed event.</summary>
        public static readonly RoutedEvent DownloadProgressEvent =
            EventManager.RegisterRoutedEvent("DownloadProgress", RoutingStrategy.Bubble, typeof(DownloadProgressEventHandler), typeof(AnimationBehavior));

        /// <summary>Adds a handler for the DownloadProgress event.</summary>
        /// <param name="d">The element.</param>
        /// <param name="handler">The handler.</param>
        public static void AddDownloadProgressHandler(DependencyObject d, DownloadProgressEventHandler handler) => (d as UIElement)?.AddHandler(DownloadProgressEvent, handler);

        /// <summary>Removes a handler for the DownloadProgress event.</summary>
        /// <param name="d">The element.</param>
        /// <param name="handler">The handler.</param>
        public static void RemoveDownloadProgressHandler(DependencyObject d, DownloadProgressEventHandler handler) => (d as UIElement)?.RemoveHandler(DownloadProgressEvent, handler);

        /// <summary>Identifies the Loaded routed event.</summary>
        public static readonly RoutedEvent LoadedEvent =
            EventManager.RegisterRoutedEvent("Loaded", RoutingStrategy.Bubble, typeof(RoutedEventHandler), typeof(AnimationBehavior));

        /// <summary>Adds a handler for the Loaded event.</summary>
        /// <param name="d">The element.</param>
        /// <param name="handler">The handler.</param>
        public static void AddLoadedHandler(DependencyObject d, RoutedEventHandler handler) => (d as UIElement)?.AddHandler(LoadedEvent, handler);

        /// <summary>Removes a handler for the Loaded event.</summary>
        /// <param name="d">The element.</param>
        /// <param name="handler">The handler.</param>
        public static void RemoveLoadedHandler(DependencyObject d, RoutedEventHandler handler) => (d as UIElement)?.RemoveHandler(LoadedEvent, handler);

        /// <summary>Identifies the AnimationStarted routed event.</summary>
        public static readonly RoutedEvent AnimationStartedEvent =
            EventManager.RegisterRoutedEvent("AnimationStarted", RoutingStrategy.Bubble, typeof(AnimationStartedEventHandler), typeof(AnimationBehavior));

        /// <summary>Adds a handler for the AnimationStarted event.</summary>
        /// <param name="d">The element.</param>
        /// <param name="handler">The handler.</param>
        public static void AddAnimationStartedHandler(DependencyObject d, AnimationStartedEventHandler handler) => (d as UIElement)?.AddHandler(AnimationStartedEvent, handler);

        /// <summary>Removes a handler for the AnimationStarted event.</summary>
        /// <param name="d">The element.</param>
        /// <param name="handler">The handler.</param>
        public static void RemoveAnimationStartedHandler(DependencyObject d, AnimationStartedEventHandler handler) => (d as UIElement)?.RemoveHandler(AnimationStartedEvent, handler);

        /// <summary>Identifies the AnimationCompleted routed event.</summary>
        public static readonly RoutedEvent AnimationCompletedEvent =
            EventManager.RegisterRoutedEvent("AnimationCompleted", RoutingStrategy.Bubble, typeof(AnimationCompletedEventHandler), typeof(AnimationBehavior));

        /// <summary>Adds a handler for the AnimationCompleted event.</summary>
        /// <param name="d">The element.</param>
        /// <param name="handler">The handler.</param>
        public static void AddAnimationCompletedHandler(DependencyObject d, AnimationCompletedEventHandler handler) => (d as UIElement)?.AddHandler(AnimationCompletedEvent, handler);

        /// <summary>Removes a handler for the AnimationCompleted event.</summary>
        /// <param name="d">The element.</param>
        /// <param name="handler">The handler.</param>
        public static void RemoveAnimationCompletedHandler(DependencyObject d, AnimationCompletedEventHandler handler) => (d as UIElement)?.RemoveHandler(AnimationCompletedEvent, handler);

        private static readonly DependencyProperty SeqNumProperty =
            DependencyProperty.RegisterAttached("SeqNum", typeof(int), typeof(AnimationBehavior), new PropertyMetadata(0));

        private static readonly DependencyProperty ControllerProperty =
            DependencyProperty.RegisterAttached("Controller", typeof(WpfControllerBase), typeof(AnimationBehavior), new PropertyMetadata(null));

        private static void SourceChanged(DependencyObject o, DependencyPropertyChangedEventArgs e)
        {
            if (o is Image image)
            {
                InitAnimation(image);
            }
        }

        private static void RepeatBehaviorChanged(DependencyObject o, DependencyPropertyChangedEventArgs e)
        {
            if (o is Image image && image.GetValue(ControllerProperty) is WpfControllerBase controller)
            {
                ApplyRepeat(controller, (RepeatBehavior)e.NewValue);
            }
        }

        private static void DownscaleToDisplayChanged(DependencyObject o, DependencyPropertyChangedEventArgs e)
        {
            if (o is Image image && image.GetValue(ControllerProperty) is WpfControllerBase controller)
            {
                controller.SetDownscaleToDisplay((bool)e.NewValue);
            }
        }

        private static void ScalingFilterChanged(DependencyObject o, DependencyPropertyChangedEventArgs e)
        {
            if (o is Image image && image.GetValue(ControllerProperty) is WpfControllerBase controller)
            {
                controller.SetScalingFilter((ScalingFilter)e.NewValue);
            }
        }

        /// <summary>Maps a WPF RepeatBehavior onto the native repeat text, or a time limit for duration based ones.</summary>
        private static void ApplyRepeat(WpfControllerBase controller, RepeatBehavior repeat)
        {
            TimeSpan? limit = null;
            string text;
            if (repeat.HasCount)
            {
                // Zero (the default) means: follow the loop count stored in the GIF.
                text = ((int)Math.Ceiling(repeat.Count)).ToString(CultureInfo.InvariantCulture) + "x";
            }
            else
            {
                text = "Forever";
                if (repeat.HasDuration)
                {
                    limit = repeat.Duration;
                }
            }

            controller.SetRepeatDuration(limit);
            controller.SetRepeatBehavior(text);
        }

        private static async void InitAnimation(Image image)
        {
            // Wait until the image is in the visual tree; tear down and wait again when it leaves it.
            image.Loaded -= Image_Loaded;
            image.Unloaded -= Image_Unloaded;
            if (!image.IsLoaded)
            {
                image.Loaded += Image_Loaded;
                return;
            }

            image.Unloaded += Image_Unloaded;

            int seqNum = NextSeq(image);
            image.Source = null;
            ClearAnimator(image);

            Stream? stream = GetSourceStream(image);
            Uri? uri = null;
            try
            {
                if (stream == null)
                {
                    uri = GetAbsoluteUri(image);
                    if (uri == null)
                    {
                        return;
                    }
                }

                if (DesignerProperties.GetIsInDesignMode(image) && !GetAnimateInDesignMode(image))
                {
                    SetStaticImage(image, uri, stream != null ? GifBehavior.ReadAll(stream) : null);
                    return;
                }

                string? path = null;
                byte[]? bytes = null;
                if (stream != null)
                {
                    bytes = GifBehavior.ReadAll(stream);
                }
                else
                {
                    var progress = new Progress<int>(percent => image.RaiseEvent(new DownloadProgressEventArgs(image, percent)));
                    (path, bytes) = await GifSourceLoader.LoadAsync(uri!, progress);
                }

                if (GetSeq(image) != seqNum)
                {
                    return;
                }

                if (!LooksLikeGif(path, bytes))
                {
                    SetStaticImage(image, uri, bytes);
                    image.RaiseEvent(new RoutedEventArgs(LoadedEvent, image));
                    return;
                }

                StartController(image, seqNum, path, bytes);
            }
            catch (Exception ex)
            {
                image.RaiseEvent(new AnimationErrorEventArgs(image, ex, AnimationErrorKind.Loading));
            }
        }

        private static void StartController(Image image, int seqNum, string? path, byte[]? bytes)
        {
            WpfControllerBase? controller = null;
            Action onLoaded = () =>
            {
                if (GetSeq(image) != seqNum)
                {
                    controller!.Dispose();
                    return;
                }

                var animator = new Animator(controller!, image);
                animator.Error += (s, e) => image.RaiseEvent(e);
                animator.AnimationStarted += (s, e) => image.RaiseEvent(e);
                animator.AnimationCompleted += (s, e) => image.RaiseEvent(e);

                ApplyRepeat(controller!, GetRepeatBehavior(image));
                controller!.SetScalingFilter(GetScalingFilter(image));
                controller.SetDownscaleToDisplay(GetDownscaleToDisplay(image));
                if (GetCacheFramesInMemory(image))
                {
                    controller.CacheAllFrames();
                }

                SetAnimator(image, animator);
                image.RaiseEvent(new RoutedEventArgs(LoadedEvent, image));
                if (GetAutoStart(image))
                {
                    animator.Play();
                }
            };
            Action<Exception> onError = ex =>
            {
                if (GetSeq(image) == seqNum)
                {
                    image.RaiseEvent(new AnimationErrorEventArgs(image, ex, AnimationErrorKind.Loading));
                }
            };

            bool gpu = GetRenderMode(image) == GifRenderMode.D3DImage;
            if (bytes != null)
            {
                controller = gpu
                    ? new GifAnimationControllerD3D(image, bytes, onLoaded, onError)
                    : new GifAnimationController(image, bytes, onLoaded, onError);
            }
            else
            {
                controller = gpu
                    ? new GifAnimationControllerD3D(image, path!, onLoaded, onError)
                    : new GifAnimationController(image, path!, onLoaded, onError);
            }

            image.SetValue(ControllerProperty, controller);
        }

        private static bool LooksLikeGif(string? path, byte[]? bytes)
        {
            if (bytes != null)
            {
                return GifSourceLoader.IsGif(bytes);
            }

            try
            {
                using (var file = File.OpenRead(path!))
                {
                    var header = new byte[3];
                    return file.Read(header, 0, 3) == 3 && GifSourceLoader.IsGif(header);
                }
            }
            catch (IOException)
            {
                // Let the controller report the missing file as a loading error.
                return true;
            }
        }

        /// <summary>Shows a non-GIF source (or the designer preview) as an ordinary static image.</summary>
        private static void SetStaticImage(Image image, Uri? uri, byte[]? bytes)
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                if (bytes != null)
                {
                    bitmap.StreamSource = new MemoryStream(bytes);
                }
                else if (uri != null)
                {
                    bitmap.UriSource = uri;
                }

                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.EndInit();
                image.Source = bitmap;
            }
            catch
            {
                image.Source = null;
            }
        }

        private static Uri? GetAbsoluteUri(Image image)
        {
            Uri? uri = GetSourceUri(image);
            if (uri == null || uri.IsAbsoluteUri)
            {
                return uri;
            }

            // Relative to the XAML document when it has a base; otherwise LoadAsync resolves it as a path.
            Uri? baseUri = ((IUriContext)image).BaseUri;
            return baseUri != null ? new Uri(baseUri, uri) : uri;
        }

        private static void ClearAnimator(Image image)
        {
            if (image.GetValue(ControllerProperty) is WpfControllerBase controller)
            {
                controller.Dispose();
                image.SetValue(ControllerProperty, null);
            }

            SetAnimator(image, null);
        }

        private static int GetSeq(DependencyObject obj) => (int)obj.GetValue(SeqNumProperty);

        private static int NextSeq(DependencyObject obj)
        {
            int next = GetSeq(obj) + 1;
            obj.SetValue(SeqNumProperty, next);
            return next;
        }

        private static void Image_Loaded(object sender, RoutedEventArgs e)
        {
            var image = (Image)sender;
            image.Loaded -= Image_Loaded;
            InitAnimation(image);
        }

        private static void Image_Unloaded(object sender, RoutedEventArgs e)
        {
            var image = (Image)sender;
            image.Unloaded -= Image_Unloaded;
            image.Loaded += Image_Loaded;
            NextSeq(image);
            image.Source = null;
            ClearAnimator(image);
        }
    }
}
