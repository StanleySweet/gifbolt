// <copyright file="Interop.cs" company="GifBolt Contributors">
// Copyright (c) 2026 GifBolt Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>
// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 GifBolt Contributors

using System;
using System.Linq;
using System.Runtime.InteropServices;

namespace GifBolt
{

    /// <summary>
    /// Struct returned by frame advance function.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct FrameAdvanceResult
    {
        /// <summary>Gets the next frame index.</summary>
        public int NextFrame;

        /// <summary>Gets 1 if animation is complete, 0 otherwise.</summary>
        public int IsComplete;

        /// <summary>Gets the updated repeat count.</summary>
        public int UpdatedRepeatCount;

        public FrameAdvanceResult()
        {
            this.NextFrame = 0;
            this.IsComplete = 0;
            this.UpdatedRepeatCount = 0;
        }

        public FrameAdvanceResult(int nextFrame, bool isComplete, int updatedRepeatCount)
        {
            this.NextFrame = nextFrame;
            this.IsComplete = isComplete ? 1 : 0;
            this.UpdatedRepeatCount = updatedRepeatCount;
        }
    }

    /// <summary>
    /// Consolidated result of a timed frame advance operation.
    /// Combines frame advancement, timing, and repeat count management in a single operation.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct FrameAdvanceTimedResult
    {
        /// <summary>Gets the next frame index after advancement.</summary>
        public int NextFrame;

        /// <summary>Gets 1 if animation is complete, 0 otherwise.</summary>
        public int IsComplete;

        /// <summary>Gets the updated repeat count (-1=infinite, 0=stop, >0=remaining repeats).</summary>
        public int UpdatedRepeatCount;

        /// <summary>Gets the effective frame delay in milliseconds (after minimum threshold applied).</summary>
        public int EffectiveDelayMs;

        public FrameAdvanceTimedResult()
        {
            this.NextFrame = 0;
            this.IsComplete = 0;
            this.UpdatedRepeatCount = 0;
            this.EffectiveDelayMs = 0;
        }

        public FrameAdvanceTimedResult(int nextFrame, bool isComplete, int updatedRepeatCount, int effectiveDelayMs)
        {
            this.NextFrame = nextFrame;
            this.IsComplete = isComplete ? 1 : 0;
            this.UpdatedRepeatCount = updatedRepeatCount;
            this.EffectiveDelayMs = effectiveDelayMs;
        }
    }

    /// <summary>
    /// Image scaling filter types for resizing operations.
    /// </summary>
    public enum ScalingFilter
    {
        /// <summary>No scaling filter: native GIF resolution, except that an image shown smaller than the GIF gets the frames shrunk to its size with <see cref="Area"/> (opt out with DownscaleToDisplay).</summary>
        None = -1,

        /// <summary>Nearest-neighbor (point) sampling - fastest scaling, lowest quality.</summary>
        Nearest = 0,

        /// <summary>Bilinear interpolation - good balance of speed and quality.</summary>
        Bilinear = 1,

        /// <summary>Bicubic interpolation - higher quality, slower.</summary>
        Bicubic = 2,

        /// <summary>Lanczos resampling - highest quality, slowest.</summary>
        Lanczos = 3,

        /// <summary>
        /// Exact area average: every output pixel is the mean of the source pixels it covers. The best
        /// quality for shrinking and cheap; it only shrinks (an output larger than the GIF stays native).
        /// Chosen automatically for images shown smaller than the GIF while the filter is <see cref="None"/>.
        /// </summary>
        Area = 4,
    }

    /// <summary>
    /// Animation state snapshot structure.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct AnimationState
    {
        /// <summary>Gets the currently displayed frame index (0-based).</summary>
        public int CurrentFrame;

        /// <summary>Gets the repeat count (-1=infinite, 0=complete, >0=remaining).</summary>
        public int RepeatCount;

        /// <summary>Gets 1 if animation is playing, 0 if paused/stopped.</summary>
        public int IsPlaying;

        /// <summary>Gets 1 if animation loops, 0 for single playback.</summary>
        public int IsLooping;
    }

    /// <summary>
    /// Result of animation context advance operation.
    /// </summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct AnimationAdvanceResult
    {
        /// <summary>Gets the next frame index.</summary>
        public int NextFrame;

        /// <summary>Gets 1 if animation is complete, 0 otherwise.</summary>
        public int IsComplete;

        /// <summary>Gets the updated repeat count.</summary>
        public int UpdatedRepeatCount;

        /// <summary>Gets the effective frame delay in milliseconds.</summary>
        public int EffectiveDelayMs;
    }
}

namespace GifBolt.Internal
{
    /// <summary>
    /// P/Invoke declarations for GifBolt.Native. The library is located by a custom search (see below) before first use.
    /// Provides managed access to native decoder functions without delay-load dependencies.
    /// </summary>
    internal static class Native
    {
        // Exact Windows file name: the loader treats "GifBolt.Native" as already having an extension and may not match the preloaded module.
        // On net6+ the DllImportResolver maps this name to the right file on every OS.
        private const string LibraryName = "GifBolt.Native.dll";

        private static IntPtr _hModule = IntPtr.Zero;

        // The static constructor loads the library before the first P/Invoke below runs.
        static Native()
        {
#if NET6_0_OR_GREATER
            // Cross-platform loader for .NET 6+
            LoadLibraryCrossPlatform();
#else
            // Windows-only loader for .NET Standard 2.0
            LoadLibraryWindows();
#endif
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct VersionInfo
        {
            /// <summary>Gets the major version number.</summary>
            public int Major;

            /// <summary>Gets the minor version number.</summary>
            public int Minor;

            /// <summary>Gets the patch version number.</summary>
            public int Patch;

            /// <summary>Native <c>const char*</c> version string; must be present so the layout matches the C struct.</summary>
            public IntPtr NativeVersionString;

            /// <summary>Gets the version string (e.g., "1.0.0").</summary>
            /// <remarks>
            /// Constructed from major.minor.patch by the wrapper method.
            /// </remarks>
            public string VersionString => $"{this.Major}.{this.Minor}.{this.Patch}";
        }

        /// <summary>
        /// Struct containing consolidated GIF metadata.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct DecoderMetadata
        {
            /// <summary>Gets the image width in pixels.</summary>
            public int Width;

            /// <summary>Gets the image height in pixels.</summary>
            public int Height;

            /// <summary>Gets the total number of frames.</summary>
            public int FrameCount;

            /// <summary>Gets the loop count (-1=infinite, >=0=specific count).</summary>
            public int LoopCount;

            /// <summary>Gets the minimum frame delay threshold in milliseconds.</summary>
            public int MinFrameDelayMs;

            /// <summary>Gets the maximum number of frames to cache.</summary>
            public uint MaxCachedFrames;
        }

        /// <summary>
        /// Builds the ordered list of places to look for the native library: next to the assembly,
        /// the application base directory, the current directory, then the bare name (system search).
        /// </summary>
        private static string[] SearchPaths(string fileName, bool includeArchFolders)
        {
            string arch = Environment.Is64BitProcess ? "x64" : "x86";
            string[] roots =
            {
                System.IO.Path.GetDirectoryName(typeof(Native).Assembly.Location) ?? string.Empty,
                AppDomain.CurrentDomain.BaseDirectory,
                Environment.CurrentDirectory,
            };

            var paths = new System.Collections.Generic.List<string>();
            foreach (string root in roots)
            {
                if (includeArchFolders)
                {
                    paths.Add(System.IO.Path.Combine(root, arch, fileName));
                }

                paths.Add(System.IO.Path.Combine(root, fileName));
            }

            paths.Add(fileName);
            return paths.ToArray();
        }

#if NET6_0_OR_GREATER
        /// <summary>
        /// Cross-platform native library loading for .NET 6+.
        /// Searches in multiple standard locations before throwing.
        /// </summary>
        private static void LoadLibraryCrossPlatform()
        {
            const string baseName = "GifBolt.Native";
            string libraryName;
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                libraryName = $"{baseName}.dll";
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                libraryName = $"lib{baseName}.dylib";
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                libraryName = $"lib{baseName}.so";
            }
            else
            {
                throw new PlatformNotSupportedException("Unsupported platform for GifBolt.Native");
            }

            // The assembly-aware overload follows the app's deps.json, so it finds runtimes/<rid>/native from the NuGet package.
            if (NativeLibrary.TryLoad(baseName, typeof(Native).Assembly, null, out _hModule))
            {
                NativeLibrary.SetDllImportResolver(
                    typeof(Native).Assembly,
                    (name, assembly, path) => name == LibraryName ? _hModule : IntPtr.Zero);
                return;
            }

            string[] searchPaths = SearchPaths(libraryName, includeArchFolders: false);

            DllNotFoundException? lastException = null;
            foreach (string searchPath in searchPaths)
            {
                try
                {
                    _hModule = NativeLibrary.Load(searchPath);
                    NativeLibrary.SetDllImportResolver(
                        typeof(Native).Assembly,
                        (name, assembly, path) => name == LibraryName ? _hModule : IntPtr.Zero);
                    return;
                }
                catch (DllNotFoundException ex)
                {
                    lastException = ex;
                }
            }


            // If we get here, we couldn't load from any path
            throw new DllNotFoundException(
                $"Could not load {libraryName}. Searched in:\n" +
                string.Join("\n", searchPaths) +
                $"\n\nMake sure the native library is built and copied to the output directory.\n" +
                $"Build the native library with: cmake --build build --config Debug",
                lastException);
        }

#else
        // Windows-only native library loading for .NET Standard 2.0
        private static void LoadLibraryWindows()
        {
            const string dllName = "GifBolt.Native";

            string[] searchPaths = SearchPaths(dllName + ".dll", includeArchFolders: true);

            bool loaded = false;
            foreach (string dllPath in searchPaths)
            {
                if (string.IsNullOrEmpty(dllPath))
                {
                    continue;
                }

                if (System.IO.File.Exists(dllPath) || dllPath == dllName + ".dll")
                {
                    IntPtr result = LoadLibrary(dllPath);
                    if (result != IntPtr.Zero)
                    {
                        _hModule = result;
                        loaded = true;

                        break;
                    }
                    else
                    {
                        // LoadLibrary failed - log the error
                        int lastError = Marshal.GetLastWin32Error();
                        System.Diagnostics.Debug.WriteLine(
                            $"LoadLibrary failed for '{dllPath}': error {lastError} (0x{lastError:X8})");
                    }
                }
            }

            if (!loaded || _hModule == IntPtr.Zero)
            {
                throw new DllNotFoundException(
                    $"Could not load {dllName}.dll from any search path. Searched:\n" +
                    string.Join("\n", searchPaths.Where(p => !string.IsNullOrEmpty(p))) +
                    $"\n\nPossible causes:\n" +
                    $"- DLL not found at expected location\n" +
                    $"- Missing C++ runtime (vcruntime140.dll, msvcp140.dll)\n" +
                    $"- Missing DirectX libraries\n" +
                    $"- DLL is incompatible architecture\n" +
                    $"\nProcess is 64-bit: {Environment.Is64BitProcess}");
            }
        }

#endif

        // Kernel32 functions for Windows-only manual DLL loading
        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadLibrary(string dllToLoad);




        /// <summary>
        /// Creates a new GifBolt decoder instance.
        /// </summary>
        /// <returns>Pointer to the newly created decoder.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_create", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr gb_decoder_create();

        /// <summary>
        /// Creates a new GifBolt decoder instance with a specified rendering backend.
        /// </summary>
        /// <param name="backend">The rendering backend to use (0=Dummy, 1=D3D11, 2=Metal, 3=D3D9Ex).</param>
        /// <returns>Pointer to the newly created decoder, or IntPtr.Zero if the backend is unavailable.</returns>
        /// <remarks>
        /// Use this to create decoders with GPU acceleration on Windows (D3D11 or D3D9Ex).
        /// Dummy backend is always available for fallback. Metal backend requires macOS/iOS.
        /// </remarks>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_create_with_backend", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr gb_decoder_create_with_backend(int backend);

        /// <summary>
        /// Destroys a GifBolt decoder instance.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder to destroy.</param>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_destroy", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void gb_decoder_destroy(IntPtr decoder);

        /// <summary>
        /// Loads a GIF from a file path into the decoder.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <param name="path">File path of the GIF to load.</param>
        /// <returns>Status code (0 = success, non-zero = error).</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_load_from_path", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
        internal static extern int gb_decoder_load_from_path(DecoderHandle decoder, string path);

        /// <summary>
        /// Loads a GIF from an in-memory buffer into the decoder.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <param name="buffer">Pointer to the GIF data buffer.</param>
        /// <param name="length">Length of the buffer in bytes.</param>
        /// <returns>Status code (0 = success, non-zero = error).</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_load_from_memory", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_decoder_load_from_memory(DecoderHandle decoder, IntPtr buffer, int length);

        /// <summary>
        /// Waits until the GIF is parsed and returns a reference to it (release with <see cref="gb_source_release"/>).
        /// </summary>
        /// <param name="decoder">The decoder.</param>
        /// <returns>The shared source, or zero when nothing loaded.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_share_source", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr gb_decoder_share_source(DecoderHandle decoder);

        /// <summary>
        /// Makes a decoder use a shared source instead of loading the GIF again.
        /// </summary>
        /// <param name="decoder">The decoder.</param>
        /// <param name="source">A source from <see cref="gb_decoder_share_source"/>.</param>
        /// <returns>1 on success.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_attach_source", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_decoder_attach_source(DecoderHandle decoder, IntPtr source);

        /// <summary>
        /// Releases a reference to a shared source.
        /// </summary>
        /// <param name="source">The source.</param>
        [DllImport(LibraryName, EntryPoint = "gb_source_release", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void gb_source_release(IntPtr source);

        /// <summary>
        /// Gets the number of frames in the loaded GIF.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <returns>Total frame count.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_get_frame_count", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_decoder_get_frame_count(DecoderHandle decoder);

        /// <summary>
        /// Gets the width of the GIF frames.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <returns>Frame width in pixels.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_get_width", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_decoder_get_width(DecoderHandle decoder);

        /// <summary>
        /// Gets the height of the GIF frames.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <returns>Frame height in pixels.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_get_height", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_decoder_get_height(DecoderHandle decoder);

        /// <summary>
        /// Gets the loop count of the GIF.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <returns>Number of times the GIF should loop (0 = infinite).</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_get_loop_count", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_decoder_get_loop_count(DecoderHandle decoder);

        /// <summary>
        /// Gets consolidated GIF metadata (width, height, frame count, loop count) in a single call.
        /// More efficient than making separate calls to get individual metadata values.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <returns>A DecoderMetadata struct containing all metadata.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_get_metadata", CallingConvention = CallingConvention.Cdecl)]
        internal static extern DecoderMetadata gb_decoder_get_metadata(DecoderHandle decoder);

        /// <summary>
        /// Gets the delay of a specific frame in milliseconds.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <param name="index">Index of the frame.</param>
        /// <returns>Frame delay in milliseconds.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_get_frame_delay_ms", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_decoder_get_frame_delay_ms(DecoderHandle decoder, int index);

        /// <summary>
        /// Gets the raw RGBA32 pixel data for a frame.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <param name="index">Index of the frame.</param>
        /// <param name="byteCount">Returns the number of bytes in the pixel buffer.</param>
        /// <returns>Pointer to the RGBA32 pixel data.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_get_frame_pixels_rgba32", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr gb_decoder_get_frame_pixels_rgba32(DecoderHandle decoder, int index, out int byteCount);

        /// <summary>
        /// Gets the raw BGRA32 premultiplied pixel data for a frame.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <param name="index">Index of the frame.</param>
        /// <param name="byteCount">Returns the number of bytes in the pixel buffer.</param>
        /// <returns>Pointer to the BGRA32 premultiplied pixel data.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_get_frame_pixels_bgra32_premultiplied", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr gb_decoder_get_frame_pixels_bgra32_premultiplied(DecoderHandle decoder, int index, out int byteCount);

        /// <summary>
        /// Gets the background color of the GIF.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <returns>Background color as 0xAARRGGBB.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_get_background_color", CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint gb_decoder_get_background_color(DecoderHandle decoder);

        /// <summary>
        /// Checks if the GIF contains transparent pixels.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <returns>1 if the GIF has transparency; 0 otherwise.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_has_transparency", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_decoder_has_transparency(DecoderHandle decoder);

        /// <summary>
        /// Sets the minimum frame delay for the decoder.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <param name="minDelayMs">Minimum frame delay in milliseconds.</param>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_set_min_frame_delay_ms", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void gb_decoder_set_min_frame_delay_ms(DecoderHandle decoder, int minDelayMs);

        /// <summary>
        /// Gets the minimum frame delay for the decoder.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <returns>Minimum frame delay in milliseconds.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_get_min_frame_delay_ms", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_decoder_get_min_frame_delay_ms(DecoderHandle decoder);

        /// <summary>
        /// Sets the maximum number of frames to cache in memory.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <param name="maxFrames">Maximum number of frames to keep in the cache.</param>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_set_max_cached_frames", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void gb_decoder_set_max_cached_frames(DecoderHandle decoder, uint maxFrames);

        /// <summary>
        /// Gets the maximum number of frames cached in memory.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <returns>Maximum number of cached frames.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_get_max_cached_frames", CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint gb_decoder_get_max_cached_frames(DecoderHandle decoder);

        /// <summary>
        /// Gets scaled BGRA32 premultiplied pixel data for a frame.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <param name="index">Index of the frame.</param>
        /// <param name="targetWidth">Desired width of the output frame.</param>
        /// <param name="targetHeight">Desired height of the output frame.</param>
        /// <param name="outWidth">Returns the width of the scaled frame.</param>
        /// <param name="outHeight">Returns the height of the scaled frame.</param>
        /// <param name="byteCount">Returns the number of bytes in the pixel buffer.</param>
        /// <param name="filterType">Scaling filter type (e.g., nearest, bilinear).</param>
        /// <returns>Pointer to the scaled BGRA32 premultiplied pixel data.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_get_frame_pixels_bgra32_premultiplied_scaled", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr gb_decoder_get_frame_pixels_bgra32_premultiplied_scaled(DecoderHandle decoder, int index, int targetWidth, int targetHeight, out int outWidth, out int outHeight, out int byteCount, int filterType);

        /// <summary>
        /// Gets complete version information in a single call.
        /// More efficient than making separate calls to get major, minor, and patch.
        /// </summary>
        /// <returns>A VersionInfo struct containing version details.</returns>
        internal static VersionInfo gb_version_get_info()
        {
            var result = Raw.gb_version_get_info();
            return result;
        }

        /// <summary>
        /// Gets the major version of GifBolt.
        /// </summary>
        /// <returns>Major version number.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_version_get_major", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_version_get_major();

        /// <summary>
        /// Gets the minor version of GifBolt.
        /// </summary>
        /// <returns>Minor version number.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_version_get_minor", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_version_get_minor();

        /// <summary>
        /// Gets the patch version of GifBolt.
        /// </summary>
        /// <returns>Patch version number.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_version_get_patch", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_version_get_patch();

        /// <summary>
        /// Gets the version string of GifBolt.
        /// </summary>
        /// <returns>Pointer to a null-terminated version string.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_version_get_string", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
        internal static extern IntPtr gb_version_get_string();

        /// <summary>
        /// Gets the version as a single integer (major*10000 + minor*100 + patch).
        /// </summary>
        /// <returns>Integer representation of the version.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_version_get_int", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_version_get_int();

        /// <summary>
        /// Checks if the current GifBolt version is at least the given version.
        /// </summary>
        /// <param name="major">Major version.</param>
        /// <param name="minor">Minor version.</param>
        /// <param name="patch">Patch version.</param>
        /// <returns>1 if current version >= specified version, 0 otherwise.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_version_check", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_version_check(int major, int minor, int patch);

        /// <summary>
        /// Starts prefetching frames from a specified start frame.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <param name="startFrame">Index of the frame to start prefetching from.</param>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_start_prefetching", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void gb_decoder_start_prefetching(DecoderHandle decoder, int startFrame);

        /// <summary>
        /// Stops prefetching frames.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_stop_prefetching", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void gb_decoder_stop_prefetching(DecoderHandle decoder);

        /// <summary>
        /// Sets the current frame index of the decoder.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <param name="currentFrame">Frame index to set as current.</param>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_set_current_frame", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void gb_decoder_set_current_frame(DecoderHandle decoder, int currentFrame);

        /// <summary>
        /// Resets the canvas composition state for looping.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_reset_canvas", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void gb_decoder_reset_canvas(DecoderHandle decoder);

        /// <summary>
        /// Gets the rendering backend type.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <returns>Backend ID: 0=Dummy, 1=D3D11, 2=Metal; -1 on error.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_get_backend", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_decoder_get_backend(DecoderHandle decoder);

        /// <summary>
        /// Gets the native GPU texture pointer for zero-copy rendering.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <param name="frameIndex">The frame index to get the texture for.</param>
        /// <returns>Native texture pointer (ID3D11Texture2D* or MTLTexture*), or IntPtr.Zero on error.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_get_native_texture_ptr", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr gb_decoder_get_native_texture_ptr(DecoderHandle decoder, int frameIndex);

        /// <summary>
        /// Updates the GPU texture with the specified frame's pixel data.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <param name="frameIndex">The frame index to update to.</param>
        /// <returns>1 if update succeeded; 0 otherwise.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_update_gpu_texture", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_decoder_update_gpu_texture(DecoderHandle decoder, int frameIndex);

        /// <summary>
        /// Advances to the next frame and updates the GPU texture with automatic looping.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <returns>1 if frame advanced and texture updated; 0 on error.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_advance_and_update_gpu_texture", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_decoder_advance_and_update_gpu_texture(DecoderHandle decoder);

        /// <summary>
        /// Gets the native GPU texture pointer for the current frame.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <returns>Native texture pointer (ID3D9Surface* for D3D, MTLTexture* for Metal), or IntPtr.Zero on error.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_get_current_gpu_texture_ptr", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr gb_decoder_get_current_gpu_texture_ptr(DecoderHandle decoder);

        /// <summary>
        /// Uploads BGRA premultiplied canvas pixels, decoded elsewhere, to the decoder's streaming texture.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <param name="pixels">Width * height * 4 bytes.</param>
        /// <param name="byteCount">Number of bytes at <paramref name="pixels"/>.</param>
        /// <returns>1 if the texture was updated; 0 otherwise.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_upload_gpu_pixels", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_decoder_upload_gpu_pixels(DecoderHandle decoder, IntPtr pixels, int byteCount);

        /// <summary>
        /// Gets the native pointer of the streaming texture (the surface to show now).
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <returns>Native texture pointer, or IntPtr.Zero before the first upload.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_get_gpu_stream_texture_ptr", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr gb_decoder_get_gpu_stream_texture_ptr(DecoderHandle decoder);

        /// <summary>
        /// Gets the last error message from a backend initialization failure.
        /// </summary>
        /// <returns>Error message string, or empty string if no error.</returns>
        internal static string GB_decoder_get_last_error()
        {
            var ptr = Raw.gb_decoder_get_last_error();
            return ptr != IntPtr.Zero ? Marshal.PtrToStringAnsi(ptr) ?? string.Empty : string.Empty;
        }

        /// <summary>
        /// Performs consolidated frame advancement with timing and repeat count management (in C++).
        /// </summary>
        /// <param name="currentFrame">The current frame index (0-based).</param>
        /// <param name="frameCount">The total number of frames in the GIF.</param>
        /// <param name="repeatCount">The current repeat count (-1 = infinite, 0 = stop, >0 = repeat N times).</param>
        /// <param name="rawFrameDelayMs">The raw frame delay from GIF metadata (in milliseconds).</param>
        /// <param name="minFrameDelayMs">The minimum frame delay threshold (in milliseconds).</param>
        /// <returns>A FrameAdvanceTimedResult containing the next frame, timing info, and updated state.</returns>
        /// <remarks>
        /// This function consolidates frame advancement, delay computation, and repeat count
        /// management into a single operation, reducing the overhead of multiple P/Invoke calls.
        /// </remarks>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_advance_frame_timed", CallingConvention = CallingConvention.Cdecl)]
        internal static extern FrameAdvanceTimedResult gb_decoder_advance_frame_timed(int currentFrame, int frameCount, int repeatCount, int rawFrameDelayMs, int minFrameDelayMs);

        /// <summary>
        /// Computes the repeat count from a repeat behavior string (in C++).
        /// </summary>
        /// <param name="repeatBehavior">The repeat behavior string (e.g., "Forever", "3x", "0x", or null).</param>
        /// <param name="isLooping">Whether the GIF metadata indicates infinite looping.</param>
        /// <returns>-1 for infinite repeat, positive integer for finite repeats.</returns>
        internal static int gb_decoder_compute_repeat_count(string? repeatBehavior, int isLooping)
             => Raw.gb_decoder_compute_repeat_count(repeatBehavior ?? string.Empty, isLooping);

        /// <summary>
        /// Calculates adaptive cache size based on frame count and percentage (in C++).
        /// </summary>
        /// <param name="frameCount">Total number of frames in the GIF.</param>
        /// <param name="cachePercentage">Percentage of frames to cache (0.0 to 1.0).</param>
        /// <param name="minCachedFrames">Minimum frames to keep cached.</param>
        /// <param name="maxCachedFrames">Maximum frames to keep cached.</param>
        /// <returns>The recommended cache size in frames.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_calculate_adaptive_cache_size", CallingConvention = CallingConvention.Cdecl)]
        internal static extern uint gb_decoder_calculate_adaptive_cache_size(int frameCount, float cachePercentage, uint minCachedFrames, uint maxCachedFrames);

        /// <summary>
        /// Gets RGBA32 pixel data as a reference-counted buffer.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <param name="index">Index of the frame.</param>
        /// <param name="buffer">Returns the pixel buffer handle.</param>
        /// <param name="byteCount">Returns the number of bytes in the pixel buffer.</param>
        /// <returns>1 if successful; 0 otherwise.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_get_frame_pixels_rgba32_buffer", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_decoder_get_frame_pixels_rgba32_buffer(
            DecoderHandle decoder, int index, out IntPtr buffer, out int byteCount);

        /// <summary>
        /// Gets BGRA32 premultiplied pixel data as a reference-counted buffer.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <param name="index">Index of the frame.</param>
        /// <param name="buffer">Returns the pixel buffer handle.</param>
        /// <param name="byteCount">Returns the number of bytes in the pixel buffer.</param>
        /// <returns>1 if successful; 0 otherwise.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_get_frame_pixels_bgra32_premultiplied_buffer", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_decoder_get_frame_pixels_bgra32_premultiplied_buffer(
            DecoderHandle decoder, int index, out IntPtr buffer, out int byteCount);

        /// <summary>
        /// Gets BGRA32 premultiplied pixels of a frame, only for the part of the canvas that changed since the
        /// frame the caller's bitmap shows when that is the previous one.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <param name="index">Index of the frame.</param>
        /// <param name="basis">The frame the caller's bitmap shows now, or -1 when unknown.</param>
        /// <param name="buffer">Returns the pixel buffer handle (tightly packed rows of the region).</param>
        /// <param name="x">Returns the left edge of the region.</param>
        /// <param name="y">Returns the top edge of the region.</param>
        /// <param name="width">Returns the width of the region.</param>
        /// <param name="height">Returns the height of the region.</param>
        /// <param name="usedBasis">Returns basis when the region is relative to it, -1 for the whole canvas.</param>
        /// <param name="byteCount">Returns the number of bytes in the pixel buffer.</param>
        /// <returns>1 if successful; 0 otherwise.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_get_frame_region_bgra32_premultiplied_buffer", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_decoder_get_frame_region_bgra32_premultiplied_buffer(
            DecoderHandle decoder, int index, int basis, out IntPtr buffer, out int x, out int y, out int width, out int height, out int usedBasis, out int byteCount);

        /// <summary>
        /// Like <see cref="gb_decoder_get_frame_region_bgra32_premultiplied_buffer"/>, for the frame scaled down
        /// to the target size with an exact area average; the region is in scaled pixels.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <param name="index">Index of the frame.</param>
        /// <param name="basis">The frame the caller's bitmap shows now, or -1 when unknown.</param>
        /// <param name="targetWidth">The scaled canvas width; 0 or the canvas width means native.</param>
        /// <param name="targetHeight">The scaled canvas height; 0 or the canvas height means native.</param>
        /// <param name="buffer">Returns the pixel buffer handle.</param>
        /// <param name="x">Returns the left edge of the region.</param>
        /// <param name="y">Returns the top edge of the region.</param>
        /// <param name="width">Returns the width of the region.</param>
        /// <param name="height">Returns the height of the region.</param>
        /// <param name="usedBasis">Returns basis when the region is relative to it, -1 for the whole canvas.</param>
        /// <param name="byteCount">Returns the number of bytes in the pixel buffer.</param>
        /// <returns>1 if successful; 0 otherwise.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_decoder_get_frame_region_bgra32_premultiplied_scaled_buffer", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_decoder_get_frame_region_bgra32_premultiplied_scaled_buffer(
            DecoderHandle decoder, int index, int basis, int targetWidth, int targetHeight, out IntPtr buffer, out int x, out int y, out int width, out int height, out int usedBasis, out int byteCount);

        /// <summary>
        /// Gets scaled BGRA32 premultiplied pixel data as a reference-counted buffer.
        /// </summary>
        /// <param name="decoder">Pointer to the decoder.</param>
        /// <param name="index">Index of the frame.</param>
        /// <param name="targetWidth">Desired width of the output frame.</param>
        /// <param name="targetHeight">Desired height of the output frame.</param>
        /// <param name="buffer">Returns the pixel buffer handle.</param>
        /// <param name="outWidth">Returns the width of the scaled frame.</param>
        /// <param name="outHeight">Returns the height of the scaled frame.</param>
        /// <param name="byteCount">Returns the number of bytes in the pixel buffer.</param>
        /// <param name="filterType">Scaling filter type (e.g., nearest, bilinear).</param>
        /// <returns>1 if successful; 0 otherwise.</returns>
        internal static int gb_decoder_get_frame_pixels_bgra32_premultiplied_scaled_buffer(
            DecoderHandle decoder, int index, int targetWidth, int targetHeight,
            out IntPtr buffer, out int outWidth, out int outHeight, out int byteCount, int filterType)
        {
            buffer = IntPtr.Zero;
            outWidth = 0;
            outHeight = 0;
            byteCount = 0;
            return Raw.gb_decoder_get_frame_pixels_bgra32_premultiplied_scaled_buffer(
                decoder, index, targetWidth, targetHeight, out buffer, out outWidth, out outHeight, out byteCount, filterType);
        }

        /// <summary>
        /// Gets the pixel data pointer from a buffer.
        /// </summary>
        /// <param name="buffer">The pixel buffer handle.</param>
        /// <returns>Pointer to pixel data, or IntPtr.Zero if invalid.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_pixel_buffer_get_data", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr gb_pixel_buffer_get_data(IntPtr buffer);

        /// <summary>
        /// Gets the size of a pixel buffer in bytes.
        /// </summary>
        /// <param name="buffer">The pixel buffer handle.</param>
        /// <returns>Size in bytes, or 0 if invalid.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_pixel_buffer_get_size", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_pixel_buffer_get_size(IntPtr buffer);

        /// <summary>
        /// Increments the reference count on a pixel buffer.
        /// </summary>
        /// <param name="buffer">The pixel buffer handle.</param>
        [DllImport(LibraryName, EntryPoint = "gb_pixel_buffer_add_ref", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void gb_pixel_buffer_add_ref(IntPtr buffer);

        /// <summary>
        /// Decrements the reference count and releases the pixel buffer if ref count reaches zero.
        /// </summary>
        /// <param name="buffer">The pixel buffer handle.</param>
        [DllImport(LibraryName, EntryPoint = "gb_pixel_buffer_release", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void gb_pixel_buffer_release(IntPtr buffer);

        /// <summary>
        /// Creates a new animation context for managing playback state.
        /// </summary>
        /// <param name="frameCount">The total number of frames in the GIF.</param>
        /// <param name="loopCount">The loop count from GIF metadata (-1=infinite, 0=no loop, >0=specific count).</param>
        /// <param name="repeatBehavior">Optional repeat behavior override (null uses loopCount).</param>
        /// <returns>A handle to the animation context, or IntPtr.Zero on error.</returns>
        internal static IntPtr gb_animation_context_create(int frameCount, int loopCount, string? repeatBehavior)
        {
            IntPtr behaviorPtr = IntPtr.Zero;
            if (!string.IsNullOrEmpty(repeatBehavior))
            {
                behaviorPtr = Marshal.StringToHGlobalAnsi(repeatBehavior);
            }

            try
            {
                return Raw.gb_animation_context_create(frameCount, loopCount, behaviorPtr);
            }
            finally
            {
                if (behaviorPtr != IntPtr.Zero)
                {
                    Marshal.FreeHGlobal(behaviorPtr);
                }
            }
        }

        /// <summary>
        /// Destroys an animation context and releases resources.
        /// </summary>
        /// <param name="context">The animation context handle to destroy.</param>
        [DllImport(LibraryName, EntryPoint = "gb_animation_context_destroy", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void gb_animation_context_destroy(IntPtr context);

        /// <summary>
        /// Gets the current animation state.
        /// </summary>
        /// <param name="context">The animation context handle.</param>
        /// <returns>An AnimationState struct containing the current state.</returns>
        [DllImport(LibraryName, EntryPoint = "gb_animation_context_get_state", CallingConvention = CallingConvention.Cdecl)]
        internal static extern GifBolt.AnimationState gb_animation_context_get_state(IntPtr context);

        /// <summary>
        /// Sets the playback state.
        /// </summary>
        /// <param name="context">The animation context handle.</param>
        /// <param name="isPlaying">1 to start playing, 0 to pause/stop.</param>
        /// <param name="doReset">1 to reset to frame 0, 0 to maintain current position.</param>
        [DllImport(LibraryName, EntryPoint = "gb_animation_context_set_playing", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void gb_animation_context_set_playing(IntPtr context, int isPlaying, int doReset);

        /// <summary>
        /// Advances to the next frame with consolidated state management.
        /// </summary>
        /// <param name="context">The animation context handle.</param>
        /// <param name="rawFrameDelayMs">The raw frame delay from GIF metadata (in milliseconds).</param>
        /// <param name="minFrameDelayMs">The minimum frame delay threshold (in milliseconds).</param>
        /// <param name="result">Receives the updated animation state and timing info.</param>
        /// <returns>1 if frame advanced successfully, 0 on error or completion.</returns>
        internal static int gb_animation_context_advance(IntPtr context, int rawFrameDelayMs, int minFrameDelayMs, out GifBolt.AnimationAdvanceResult result)
        {
            result = default;
            return Raw.gb_animation_context_advance(context, rawFrameDelayMs, minFrameDelayMs, out result);
        }

        /// <summary>
        /// Sets a custom repeat count for the animation.
        /// </summary>
        /// <param name="context">The animation context handle.</param>
        /// <param name="repeatCount">-1 for infinite, 0 to stop, >0 for specific repeat count.</param>
        [DllImport(LibraryName, EntryPoint = "gb_animation_context_set_repeat_count", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void gb_animation_context_set_repeat_count(IntPtr context, int repeatCount);

        /// <summary>
        /// Gets the current repeat count.
        /// </summary>
        /// <param name="context">The animation context handle.</param>
        /// <returns>The current repeat count (-1=infinite, 0=stop, >0=remaining).</returns>
        [DllImport(LibraryName, EntryPoint = "gb_animation_context_get_repeat_count", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_animation_context_get_repeat_count(IntPtr context);

        /// <summary>
        /// Gets the current frame index.
        /// </summary>
        /// <param name="context">The animation context handle.</param>
        /// <returns>The current frame index (0-based).</returns>
        [DllImport(LibraryName, EntryPoint = "gb_animation_context_get_current_frame", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_animation_context_get_current_frame(IntPtr context);

        /// <summary>
        /// Sets the current frame index.
        /// </summary>
        /// <param name="context">The animation context handle.</param>
        /// <param name="frameIndex">The frame index to set (0-based).</param>
        [DllImport(LibraryName, EntryPoint = "gb_animation_context_set_current_frame", CallingConvention = CallingConvention.Cdecl)]
        internal static extern void gb_animation_context_set_current_frame(IntPtr context, int frameIndex);

        /// <summary>Direct P/Invoke declarations wrapped by managed helpers below.</summary>
        private static class Raw
        {
        [DllImport(LibraryName, EntryPoint = "gb_decoder_get_frame_pixels_bgra32_premultiplied_scaled_buffer", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_decoder_get_frame_pixels_bgra32_premultiplied_scaled_buffer(DecoderHandle decoder, int index, int targetWidth, int targetHeight, out IntPtr buffer, out int outWidth, out int outHeight, out int byteCount, int filterType);

        [DllImport(LibraryName, EntryPoint = "gb_version_get_info", CallingConvention = CallingConvention.Cdecl)]
        internal static extern VersionInfo gb_version_get_info();

        [DllImport(LibraryName, EntryPoint = "gb_decoder_get_last_error", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
        internal static extern IntPtr gb_decoder_get_last_error();

        [DllImport(LibraryName, EntryPoint = "gb_decoder_compute_repeat_count", CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
        internal static extern int gb_decoder_compute_repeat_count(string repeatBehavior, int isLooping);

        [DllImport(LibraryName, EntryPoint = "gb_animation_context_create", CallingConvention = CallingConvention.Cdecl)]
        internal static extern IntPtr gb_animation_context_create(int frameCount, int loopCount, IntPtr repeatBehavior);

        [DllImport(LibraryName, EntryPoint = "gb_animation_context_advance", CallingConvention = CallingConvention.Cdecl)]
        internal static extern int gb_animation_context_advance(IntPtr context, int rawFrameDelayMs, int minFrameDelayMs, out GifBolt.AnimationAdvanceResult result);

        }
    }

    /// <summary>
    /// Safe wrapper for a native GIF decoder handle.
    /// </summary>
    internal sealed class DecoderHandle : SafeHandle
    {
        /// <summary>
        /// Initializes a new instance of the <see cref="DecoderHandle"/> class with an invalid handle.
        /// </summary>
        public DecoderHandle() : base(IntPtr.Zero, true)
        {
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="DecoderHandle"/> class with an existing native handle.
        /// </summary>
        /// <param name="handle">The native decoder pointer.</param>
        public DecoderHandle(IntPtr handle) : base(IntPtr.Zero, true)
        {
            this.SetHandle(handle);
        }

        /// <summary>
        /// Gets a value indicating whether the handle is invalid.
        /// </summary>
        public override bool IsInvalid => this.handle == IntPtr.Zero;

        /// <summary>
        /// Releases the native decoder handle.
        /// </summary>
        /// <returns>true if successfully released; otherwise false.</returns>
        protected override bool ReleaseHandle()
        {
            if (this.handle != IntPtr.Zero)
            {
                Native.gb_decoder_destroy(this.handle);
                return true;
            }

            return false;
        }
    }
}
