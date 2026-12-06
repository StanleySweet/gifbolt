// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

using System;
using System.Windows;

namespace XamlAnimatedGif
{
    /// <summary>Handler for the <see cref="AnimationBehavior.ErrorEvent"/> routed event.</summary>
    /// <param name="d">The element the event was raised on.</param>
    /// <param name="e">The event data.</param>
    public delegate void AnimationErrorEventHandler(DependencyObject d, AnimationErrorEventArgs e);

    /// <summary>Handler for the <see cref="AnimationBehavior.DownloadProgressEvent"/> routed event.</summary>
    /// <param name="d">The element the event was raised on.</param>
    /// <param name="e">The event data.</param>
    public delegate void DownloadProgressEventHandler(DependencyObject d, DownloadProgressEventArgs e);

    /// <summary>Handler for the <see cref="AnimationBehavior.AnimationStartedEvent"/> routed event.</summary>
    /// <param name="d">The element the event was raised on.</param>
    /// <param name="e">The event data.</param>
    public delegate void AnimationStartedEventHandler(DependencyObject d, AnimationStartedEventArgs e);

    /// <summary>Handler for the <see cref="AnimationBehavior.AnimationCompletedEvent"/> routed event.</summary>
    /// <param name="d">The element the event was raised on.</param>
    /// <param name="e">The event data.</param>
    public delegate void AnimationCompletedEventHandler(DependencyObject d, AnimationCompletedEventArgs e);

    /// <summary>Where an animation error happened.</summary>
    public enum AnimationErrorKind
    {
        /// <summary>The GIF could not be loaded.</summary>
        Loading,

        /// <summary>A frame could not be drawn.</summary>
        Rendering,
    }

    /// <summary>Data for the Error event.</summary>
    public class AnimationErrorEventArgs : RoutedEventArgs
    {
        /// <summary>Initializes a new instance of the <see cref="AnimationErrorEventArgs"/> class.</summary>
        /// <param name="source">The element that raised the event.</param>
        /// <param name="exception">The error.</param>
        /// <param name="kind">Where it happened.</param>
        public AnimationErrorEventArgs(object source, Exception exception, AnimationErrorKind kind)
            : base(AnimationBehavior.ErrorEvent, source)
        {
            this.Exception = exception;
            this.Kind = kind;
        }

        /// <summary>Gets the error.</summary>
        public Exception Exception { get; }

        /// <summary>Gets where the error happened.</summary>
        public AnimationErrorKind Kind { get; }
    }

    /// <summary>Data for the DownloadProgress event.</summary>
    public class DownloadProgressEventArgs : RoutedEventArgs
    {
        /// <summary>Initializes a new instance of the <see cref="DownloadProgressEventArgs"/> class.</summary>
        /// <param name="source">The element that raised the event.</param>
        /// <param name="progress">The download percentage (0 to 100).</param>
        public DownloadProgressEventArgs(object source, int progress)
            : base(AnimationBehavior.DownloadProgressEvent, source)
        {
            this.Progress = progress;
        }

        /// <summary>Gets or sets the download percentage (0 to 100).</summary>
        public int Progress { get; set; }
    }

    /// <summary>Data for the AnimationStarted event.</summary>
    public class AnimationStartedEventArgs : RoutedEventArgs
    {
        /// <summary>Initializes a new instance of the <see cref="AnimationStartedEventArgs"/> class.</summary>
        /// <param name="source">The element that raised the event.</param>
        public AnimationStartedEventArgs(object source)
            : base(AnimationBehavior.AnimationStartedEvent, source)
        {
        }
    }

    /// <summary>Data for the AnimationCompleted event.</summary>
    public class AnimationCompletedEventArgs : RoutedEventArgs
    {
        /// <summary>Initializes a new instance of the <see cref="AnimationCompletedEventArgs"/> class.</summary>
        /// <param name="source">The element that raised the event.</param>
        public AnimationCompletedEventArgs(object source)
            : base(AnimationBehavior.AnimationCompletedEvent, source)
        {
        }
    }
}
