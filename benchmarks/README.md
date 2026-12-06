# Benchmarks

`WpfBench` compiles one `Program.cs` against GifBolt.Wpf and against the
XamlAnimatedGif NuGet package (same API), shows N animated images for 10 s and
prints frames/s, CPU, allocation rate, memory and UI-thread load (see below). CI runs it on every push
(see the job summary of the `wpf` job).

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
