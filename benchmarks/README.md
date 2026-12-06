# Benchmarks

`WpfBench` compiles one `Program.cs` against GifBolt.Wpf and against the
XamlAnimatedGif NuGet package (same API), shows N animated images for 10 s and
prints frames/s, CPU, allocation rate, memory and UI-thread load (see below). CI runs it on every push
(see the job summary of the `wpf` job).

CI runs every configuration 3 times for 6 s each and the job summary shows the median with the min-max
range in brackets, for example `61.2 (35.0-84.1) %`. One run on a shared runner is not enough: CPU
differed 2 to 4 times between identical runs, so read the median, and treat a difference smaller than the
range as noise. Tables below that were measured with one 10 s run per cell are indicative only.

Run locally on Windows:

```text
dotnet build benchmarks/WpfBench/GifBolt -c Release
dotnet build benchmarks/WpfBench/Xag -c Release
benchmarks\WpfBench\GifBolt\bin\Release\net472\WpfBench.GifBolt.exe <gif> <images> <seconds> GifBolt
```

## Result (GitHub windows-latest runner, sample.gif, 128 px images)

| library | images | frames/s | CPU | alloc MB/s | peak WS MB | private MB |
|---|---|---|---|---|---|---|
| GifBolt | 1 | 7.8 | 1.6 % | 1.7 | 62.6 | 45 |
| XamlAnimatedGif | 1 | 7.9 | 8.4 % | 6.6 | 64.2 | 46 |
| GifBolt | 8 | 62.1 | 15.3 % | 13.6 | 83.4 | 64 |
| XamlAnimatedGif | 8 | 62.8 | 39.9 % | 52.8 | 74.5 | 53 |
| GifBolt | 32 | 244.5 | 34.9 % | 53.3 | 149.6 | 135 |
| XamlAnimatedGif | 32 | 251.0 | 149.4 % | 211.1 | 117.8 | 98 |

Same frame rate; GifBolt allocates about 4 times less and uses less CPU.
Memory: GifBolt now needs 1.0 to 1.3 times the peak working set of XamlAnimatedGif
(1.3 times at 32 images), down from 2 to 3 times.

Before (run 47648645243, before the memory change), same machine type:

| library | images | peak WS MB | private MB |
|---|---|---|---|
| GifBolt | 8 | 119.1 | 99 |
| GifBolt | 32 | 316.4 | 257 |

What changed it (run 47656576780): each native decoder no longer allocates an unused
4 MB zero-filled pool and a thread pool, and images that load the same file or bytes
share one parsed copy of the GIF (reference counted). Each image still keeps its own
canvas and frame cache.

A shared CI runner is noisy (CPU and frames/s moved by several percent between runs,
the XamlAnimatedGif CPU row by much more): treat the ratios as indicative.

## Latest run (5b69801, run 47673224570, windows-latest)

| library | images | frames/s | CPU | alloc MB/s | peak WS MB | private MB | UI busy | UI late p95 / max ms |
|---|---|---|---|---|---|---|---|---|
| GifBolt sample | 1 | 7.8 | 2.3 % | 0.1 | 59.6 | 42 | 0.5 % | 21 / 27 |
| Xag sample | 1 | 7.9 | 5.8 % | 6.6 | 64.6 | 46 | 0.8 % | 17 / 59 |
| GifBolt sample | 8 | 62.2 | 7.0 % | 0.2 | 77.1 | 60 | 0.9 % | 22 / 28 |
| Xag sample | 8 | 62.9 | 32.5 % | 52.9 | 74.4 | 56 | 4.5 % | 22 / 45 |
| GifBolt sample | 32 | 247.8 | 29.8 % | 0.8 | 128.8 | 110 | 2.6 % | 22 / 28 |
| Xag sample | 32 | 250.8 | 116.3 % | 210.9 | 117.9 | 100 | 24.4 % | 26 / 86 |
| GifBolt large | 1 | 20.1 | 8.3 % | 0.2 | 70.9 | 52 | 1.2 % | 22 / 28 |
| Xag large | 1 | 20.6 | 8.1 % | 11.7 | 69.4 | 54 | 2.2 % | 22 / 31 |
| GifBolt large | 4 | 78.8 | 26.8 % | 0.3 | 111.9 | 93 | 2.1 % | 22 / 32 |
| Xag large | 4 | 81.9 | 21.0 % | 46.2 | 95.5 | 69 | 6.5 % | 22 / 60 |

Same frame rate everywhere (set by the GIF delays). GifBolt uses 2 to 4 times less CPU on the
small GIF and about 3 to 9 times less UI-thread time, but on the 500 px GIF with 4 images it uses
more total CPU (26.8 % vs 21.0 %) and more memory (112 vs 96 MB peak, 93 vs 69 MB private) than
XamlAnimatedGif. Its max UI lateness is lower in every row. One run on a shared runner: treat the ratios as indicative.

## Large GIF: fewer copies, no threads per frame (issue #22)

Goal: close the gap to XamlAnimatedGif on `large.gif` (500x500, 24 frames). Measured first on
macOS (arm64, -O2) with a small harness around the native library, per frame, `large.gif`:

| step (native, old code) | ms per frame |
|---|---|
| LZW decode | 0 (giflib decodes every frame once at load: 34 ms for all 24 frames, shared by all images of the file) |
| compose onto the canvas, including the temporary frame and the copy into the frame cache | 0.297 |
| canvas to BGRA premultiplied (spawned one thread per core for each frame above 100 000 pixels) | 0.158 |
| `PixelBuffer` allocation (zero filled) | 0.009 |
| copy into the `PixelBuffer` | 0.020 |
| native total | 0.484 |
| `WritePixels`-like 1 MB memcpy (reference) | 0.018 |

Only about 20 % of the pixels of `large.gif` differ between two frames, but they are spread over the
whole frame rectangle (on average 73 % of the canvas). `sample.gif` frames cover the whole canvas.

Memory per decoder, `large.gif`, 1 MB per full frame at 4 bytes per pixel: canvas 1 MB (kept), frame
cache 2 x 1 MB, BGRA conversion buffer 1 MB, plus on the C# side one decoded-ahead buffer, the buffer
being copied and the `WriteableBitmap`. Measured through the C API with sequential playback: +4.0 MB
per decoder at 32 decoders before, +0.06 MB after.

Changes (all pixel-identical; checked against the old library on all test GIFs, every disposal
method, random access order, and by native and C# specs):

- Rasters are painted straight onto the canvas (no temporary 32-bit frame).
- The WPF path (`gb_decoder_get_frame_pixels_bgra32_premultiplied_buffer` and the new
  `gb_decoder_get_frame_region_bgra32_premultiplied_buffer`) converts the canvas straight into the
  buffer that is handed to C#: no frame cache copy, no conversion buffer, no second copy.
  The cache stays empty on this path (the pointer based API still uses it).
- The conversion runs on one thread. The delay of a frame is read from the GIF without composing it.
- `WriteableBitmap` gets only the rectangle that changed (the new frame rectangle, plus the previous
  one after "restore to background"); the bitmap must show the previous frame, otherwise the whole
  frame is written. Decode-ahead hands out a partial frame only to a bitmap that shows the frame before it.

Local native timing, same harness (ms per frame, compose and convert included):

| gif | before | after, whole frame | after, changed region |
|---|---|---|---|
| large | 0.484 | 0.320 | 0.243 |
| sample | 0.230 | 0.094 | (whole frame) |

CI, windows-latest, GifBolt rows, three runs each. Before: 47673224570 and two reruns of commit
315438e; after: 47675904129 and two reruns of 284c193 (`gh workflow run ci.yml`). Values per run,
separated by `/`:

| gif | images | CPU before | CPU after | peak WS before | peak WS after | private MB before | private MB after |
|---|---|---|---|---|---|---|---|
| large | 1 | 8.3 / 13.5 / 13.8 % | 5.3 / 4.7 / 6.9 % | 70.9 / 70.3 / 70.6 | 67.3 / 67.6 / 67.7 | 52 / 52 / 53 | 50 / 50 / 49 |
| large | 4 | 26.8 / 45.3 / 10.5 % | 21.5 / 14.0 / 17.4 % | 111.9 / 113.3 / 112.8 | 98.8 / 98.8 / 101.0 | 93 / 93 / 94 | 81 / 81 / 82 |
| sample | 8 | 7.0 / 12.6 / 3.6 % | 6.7 / 7.4 / 7.8 % | 77.1 / 77.2 / 77.1 | 71.7 / 72.1 / 72.2 | 60 / 58 / 59 | 52 / 54 / 54 |
| sample | 32 | 29.8 / 39.3 / 21.6 % | 32.0 / 26.9 / 32.4 % | 128.8 / 128.6 / 129.7 | 108.0 / 108.1 / 108.9 | 110 / 112 / 110 | 89 / 90 / 92 |

XamlAnimatedGif in the same six runs, large, 4 images: CPU 21.0, 35.9, 16.3, 35.5, 24.8, 31.3 %
(peak WS 94.8 to 96.0 MB, private 68 to 70 MB); sample, 32 images: peak WS 112.7 to 120.9 MB.

What this shows: peak working set and private bytes dropped by the same amount in every run
(large, 4 images: about 13 MB peak and 12 MB private; sample, 32 images: about 20 MB), so the
memory gain is real; GifBolt is now below XamlAnimatedGif at 32 sample images (108 vs 113 to 121 MB)
and still above it at 4 large images (99 to 101 vs 95 to 96 MB peak, 81 to 82 vs 69 to 70 MB private).
CPU on the shared runner moves by a factor of 2 to 4 between identical runs (GifBolt large x4 before:
10.5 to 45.3 %), so only the direction can be read from it: all three large x1 runs and all three
large x4 runs are lower after than their baseline median, and the large x4 mean fell from 27 % to
18 % against 27 % for XamlAnimatedGif over the same six runs; this is not a measured difference of
the size shown. Sample CPU did not change beyond noise. Which of the changes (the thread per frame,
the copies, the changed region) accounts for the CPU drop was not separated on Windows; WPF render
cost of the dirty rectangle was not measured. Frame rate is unchanged in every row, UI busy and lateness
are within noise of before. Not done: pooling the decode-ahead buffers, which might remove part of
the remaining 12 MB private gap at 4 large images.

## UI-thread load and decode-ahead

Two columns measure how much the UI thread has to do: `UI busy` is the share of wall time spent
inside dispatcher operations (`Dispatcher.Hooks`), and `UI late` is how late a 10 ms probe
`DispatcherTimer` fires (p95 and max, ms; a frame that blocks the UI shows up as lateness).
`large.gif` is 500x500, 24 frames, 40 ms each.

Bitmap mode used to decode on the UI thread. It now decodes the next frame on a thread-pool
thread while the current one is shown; the UI tick only copies the ready buffer (and decodes
synchronously when it is not ready). The first frame of every loop is still decoded on the UI thread.

GifBolt rows, `UI busy` (two runs before, one run after on the same runner type; run 47660883760,
run 47660934829 and run 47661391634):

| gif | images | UI busy before | UI busy after | frames/s before | frames/s after |
|---|---|---|---|---|---|
| sample | 8 | 3.5 %, 3.6 % | 1.4 % | 61.4, 60.4 | 61.6 |
| sample | 32 | 12.5 %, 12.8 % | 3.6 % | 244.8, 242.9 | 244.9 |
| large | 1 | 5.2 %, 6.9 % | 1.7 % | 18.7, 18.2 | 20.0 |
| large | 4 | 15.5 %, 17.4 % | 4.1 % | 73.7, 74.0 | 80.1 |

The UI thread spends roughly a third to a quarter of the time it did, and large GIFs run a little
closer to their 25 fps (the UI no longer delays the timer). `UI late` p95/max did not change
beyond noise. Whole-process CPU did not drop (large, 4 images: 34 and 38 % before, 49 % after):
the decode work moved to another thread and costs a little extra to hand over, so this helps UI
smoothness, not total CPU. One run after the change on a noisy shared runner: treat the
ratios as indicative.

## Frame cache size

Each native decoder keeps a small cache of composed frames at 4 bytes per pixel (XamlAnimatedGif
keeps 1 byte per pixel palette indices). The default was 5 frames (adaptive: 10 % of the frames,
at least 5, at most 10) and 10 at the native level. A sequential pass reads each frame a few times
in a row (delay, then pixels) and never again, so the extra frames were never reused. The default
is now 2 frames (issue #17); output pixels and run time are unchanged (checked frame by frame
against a full cache, in `OutOfOrderFrames.feature` and `GifDecoderTests.cpp`).

Where the memory went, measured with the C API on macOS (32 decoders sharing one parsed GIF,
sequential playback, process footprint after 3 passes; the footprint before the first frame is
read is 9.5 MB for `sample.gif` and 37 MB for `large.gif`, which is the per-decoder canvas, saved
canvas and bookkeeping):

| gif | cached frames | 8 decoders | 32 decoders |
|---|---|---|---|
| sample.gif (320x176, 13 frames) | 5 (old default) | 15.3 MB | 52.3 MB |
| sample.gif | 2 (new default) | 10.0 MB | 31.1 MB |
| large.gif (500x500, 24 frames) | 5 (old default) | 64.3 MB | 227.8 MB |
| large.gif | 2 (new default) | 42.9 MB | 134.4 MB |

The cache is about 80 % of the per-decoder growth; the rest is the canvas, the saved canvas for
RestorePrevious and the BGRA conversion buffer. A paletted cache (1 byte per pixel) was not done:
at 2 frames it would save at most another 0.3 MB per sample.gif decoder.

WPF benchmark, GifBolt rows only, one run before (run 47661391634) and one after (run 47663821512)
on the GitHub windows runner. The benchmark matrix has no 8 or 32 image run for `large.gif` (it
runs 1 and 4):

| gif | images | peak WS before | peak WS after | private MB before | private MB after |
|---|---|---|---|---|---|
| sample | 1 | 60.2 | 59.7 | 42 | 42 |
| sample | 8 | 82.4 | 77.2 | 64 | 60 |
| sample | 32 | 150.1 | 129.1 | 130 | 111 |
| large | 1 | 75.8 | 71.0 | 56 | 52 |
| large | 4 | 127.8 | 112.0 | 105 | 94 |

Frames/s, CPU and UI busy did not move beyond noise. The WPF saving is smaller than the native
numbers suggest because the bitmap, the WPF image and the .NET heap are in the same process and a
shared CI runner is noisy (one run each, several MB of run-to-run spread): treat these as
indicative. The remaining gap to XamlAnimatedGif at 32 images was not re-measured in this change.
