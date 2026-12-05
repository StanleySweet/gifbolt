// SPDX-License-Identifier: MIT
using System;
using System.Runtime.InteropServices;
using GifBolt.Internal;
using Reqnroll;
using Xunit;

namespace GifBolt.Specs
{
    [Binding]
    public sealed class NativeApiSteps
    {
        private IntPtr _decoder;

        [AfterScenario]
        public void Cleanup()
        {
            if (this._decoder != IntPtr.Zero)
            {
                Native.gb_decoder_destroy(this._decoder);
            }
        }

        [When("I create a decoder through the C API and load the sample GIF")]
        public void Create()
        {
            this._decoder = Native.gb_decoder_create();
            Assert.NotEqual(IntPtr.Zero, this._decoder);
            Assert.NotEqual(0, Native.gb_decoder_load_from_path(this._decoder, Sample.Path));
        }

        [Then("the C API reports the same size and frame count as the managed player")]
        public void Size()
        {
            using var player = new GifPlayer();
            Assert.True(player.Load(Sample.Path));
            Assert.Equal(player.Width, Native.gb_decoder_get_width(this._decoder));
            Assert.Equal(player.Height, Native.gb_decoder_get_height(this._decoder));
            Assert.Equal(player.FrameCount, Native.gb_decoder_get_frame_count(this._decoder));
            Assert.Equal(player.IsLooping, Native.gb_decoder_get_loop_count(this._decoder) < 0);
        }

        [Then("the C API returns raw pixel pointers for frame 0")]
        public void Pixels()
        {
            Assert.NotEqual(IntPtr.Zero, Native.gb_decoder_get_frame_pixels_rgba32(this._decoder, 0, out int a));
            Assert.True(a > 0);
            Assert.NotEqual(IntPtr.Zero, Native.gb_decoder_get_frame_pixels_bgra32_premultiplied(this._decoder, 0, out int b));
            Assert.True(b > 0);
            Assert.NotEqual(IntPtr.Zero, Native.gb_decoder_get_frame_pixels_bgra32_premultiplied_scaled(
                this._decoder, 0, 16, 16, out int w, out int h, out int c, (int)ScalingFilter.Bilinear));
            Assert.True(w > 0 && h > 0 && c > 0);
        }

        [Then("the C API reports a frame delay and a background color")]
        public void Delay()
        {
            Assert.True(Native.gb_decoder_get_frame_delay_ms(this._decoder, 0) > 0);
            _ = Native.gb_decoder_get_background_color(this._decoder);
        }

        [Then("the C API can create a dummy backend decoder")]
        public void Dummy()
        {
            IntPtr d = Native.gb_decoder_create_with_backend(0);
            Assert.NotEqual(IntPtr.Zero, d);
            Native.gb_decoder_destroy(d);
        }

        [Then("the C API reports a last error after a failed backend")]
        public void LastError()
        {
            if (OperatingSystem.IsWindows())
            {
                return;
            }

            IntPtr d = Native.gb_decoder_create_with_backend(3);
            Assert.Equal(IntPtr.Zero, d);
            Assert.False(string.IsNullOrEmpty(Native.GB_decoder_get_last_error()));
        }

        [Then("the C API computes cache sizes (\\d+) for (\\d+) frames at ([0-9.]+) with bounds (\\d+) and (\\d+)")]
        public void CacheSize(uint expected, int frames, string pct, uint min, uint max)
        {
            float p = float.Parse(pct, System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(expected, Native.gb_decoder_calculate_adaptive_cache_size(frames, p, min, max));
        }

        [Then("the C API creates a context with repeat count (\\d+) for \"(.*)\"")]
        public void Context(int count, string repeat)
        {
            IntPtr ctx = Native.gb_animation_context_create(5, -1, repeat);
            Assert.NotEqual(IntPtr.Zero, ctx);
            Assert.Equal(count, Native.gb_animation_context_get_repeat_count(ctx));
            Native.gb_animation_context_destroy(ctx);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AdvanceResult
        {
            public int NextFrame;
            public int IsComplete;
            public int UpdatedRepeatCount;
        }

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate AdvanceResult AdvanceFn(int current, int count, int repeat);

        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        private delegate int EffectiveFn(int delay, int min);

        private static T Export<T>(string name)
            where T : Delegate
        {
            string lib = OperatingSystem.IsWindows() ? "GifBolt.Native.dll" : OperatingSystem.IsMacOS() ? "libGifBolt.Native.dylib" : "libGifBolt.Native.so";
            IntPtr h = NativeLibrary.Load(System.IO.Path.Combine(AppContext.BaseDirectory, lib));
            return Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(h, name));
        }

        [Then("the C API advances frames and computes effective delays directly")]
        public void Direct()
        {
            var advance = Export<AdvanceFn>("gb_decoder_advance_frame");
            Assert.Equal(1, advance(0, 3, 1).NextFrame);
            Assert.Equal(0, advance(2, 3, -1).NextFrame);
            Assert.Equal(1, advance(2, 3, 0).IsComplete);
            Assert.Equal(1, advance(0, 0, 0).IsComplete);
            var effective = Export<EffectiveFn>("gb_decoder_get_effective_frame_delay");
            Assert.Equal(10, effective(5, 10));
            Assert.Equal(50, effective(50, 10));
        }

        [Then("the C API reports the size of a pixel buffer")]
        public void BufferSize()
        {
            using var player = new GifPlayer();
            Assert.True(player.Load(Sample.Path));
            Assert.True(player.TryGetFramePixelsBgra32PremultipliedBuffer(0, out var buffer));
            Assert.Equal(buffer.SizeInBytes, Native.gb_pixel_buffer_get_size(buffer.GetHandleForTests()));
            Assert.Equal(0, Native.gb_pixel_buffer_get_size(IntPtr.Zero));
            buffer.Dispose();
        }

        [Then("every C API call with a null decoder returns a neutral value")]
        public void NullHandles()
        {
            IntPtr z = IntPtr.Zero;
            Assert.Equal(0, Native.gb_decoder_get_frame_count(z));
            Assert.Equal(0, Native.gb_decoder_get_width(z));
            Assert.Equal(0, Native.gb_decoder_get_height(z));
            _ = Native.gb_decoder_get_loop_count(z);
            Assert.Equal(0, Native.gb_decoder_get_frame_delay_ms(z, 0));
            Assert.Equal(0, Native.gb_decoder_load_from_path(z, Sample.Path));
            Assert.Equal(IntPtr.Zero, Native.gb_decoder_get_frame_pixels_rgba32(z, 0, out _));
            Assert.Equal(IntPtr.Zero, Native.gb_decoder_get_frame_pixels_bgra32_premultiplied(z, 0, out _));
            Assert.Equal(IntPtr.Zero, Native.gb_decoder_get_frame_pixels_bgra32_premultiplied_scaled(z, 0, 4, 4, out _, out _, out _, 0));
            Assert.Equal(0, Native.gb_decoder_get_frame_pixels_rgba32_buffer(z, 0, out _, out _));
            _ = Native.gb_decoder_get_background_color(z);
            _ = Native.gb_decoder_get_backend(z);
            Native.gb_decoder_reset_canvas(z);
            Native.gb_decoder_set_current_frame(z, 1);
            Native.gb_decoder_stop_prefetching(z);
            Native.gb_decoder_start_prefetching(z, 0);
            Native.gb_decoder_destroy(z);
            Native.gb_decoder_set_min_frame_delay_ms(z, 5);
            Native.gb_decoder_set_max_cached_frames(z, 5);
            Assert.Equal(0, Native.gb_decoder_get_min_frame_delay_ms(z));
            Assert.Equal(0u, Native.gb_decoder_get_max_cached_frames(z));
            Assert.Equal(IntPtr.Zero, Native.gb_decoder_get_native_texture_ptr(z, 0));
            Assert.Equal(0, Native.gb_decoder_update_gpu_texture(z, 0));
            Assert.Equal(0, Native.gb_decoder_advance_and_update_gpu_texture(z));
            Assert.Equal(IntPtr.Zero, Native.gb_decoder_get_current_gpu_texture_ptr(z));
        }
    }
}
