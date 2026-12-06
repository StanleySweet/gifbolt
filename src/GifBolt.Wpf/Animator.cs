// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

using System;
using System.Windows;
using System.Windows.Controls;
using GifBolt.Wpf;

namespace XamlAnimatedGif
{
    /// <summary>
    /// Controls the animation of one Image. Obtain it with <see cref="AnimationBehavior.GetAnimator"/>.
    /// </summary>
    public sealed class Animator : DependencyObject, IDisposable
    {
        private readonly WpfControllerBase _controller;
        private readonly Image _image;

        internal Animator(WpfControllerBase controller, Image image)
        {
            this._controller = controller;
            this._image = image;
            controller.FrameChanged += _ => this.CurrentFrameChanged?.Invoke(this, EventArgs.Empty);
            controller.Started += () => this.AnimationStarted?.Invoke(this, new AnimationStartedEventArgs(image));
            controller.Completed += () => this.AnimationCompleted?.Invoke(this, new AnimationCompletedEventArgs(image));
            controller.RenderFailed += ex => this.Error?.Invoke(this, new AnimationErrorEventArgs(image, ex, AnimationErrorKind.Rendering));
        }

        /// <summary>Raised when the shown frame changes.</summary>
        public event EventHandler? CurrentFrameChanged;

        /// <summary>Raised when playback starts from the beginning.</summary>
        public event EventHandler<AnimationStartedEventArgs>? AnimationStarted;

        /// <summary>Raised when all repetitions are done.</summary>
        public event EventHandler<AnimationCompletedEventArgs>? AnimationCompleted;

        /// <summary>Raised when drawing a frame fails.</summary>
        public event EventHandler<AnimationErrorEventArgs>? Error;

        /// <summary>Gets the number of frames.</summary>
        public int FrameCount => this._controller.TotalFrames;

        /// <summary>Gets a value indicating whether the animation is not playing.</summary>
        public bool IsPaused => !this._controller.IsPlaying;

        /// <summary>Gets a value indicating whether all repetitions are done.</summary>
        public bool IsComplete => this._controller.IsComplete;

        /// <summary>Gets or sets the index of the shown frame. Setting it shows that frame.</summary>
        public int CurrentFrameIndex
        {
            get => this._controller.CurrentFrameIndex;
            set => this._controller.GoToFrame(value);
        }

        /// <summary>Starts or resumes the animation.</summary>
        public void Play() => this._controller.Play();

        /// <summary>Pauses the animation on the current frame.</summary>
        public void Pause() => this._controller.Pause();

        /// <summary>Goes back to the first frame; keeps playing when it was playing.</summary>
        public void Rewind() => this._controller.Rewind();

        /// <summary>Releases the animation.</summary>
        public void Dispose() => this._controller.Dispose();

        /// <inheritdoc/>
        public override string ToString() => $"GIF animation, {this.FrameCount} frames, on {this._image.GetType().Name}";
    }
}
