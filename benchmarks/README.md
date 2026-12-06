# Benchmarks

`WpfBench` compiles one `Program.cs` against GifBolt.Wpf and against the
XamlAnimatedGif NuGet package (same API), shows N animated images for 10 s and
prints frames/s, CPU, allocation rate and memory. CI runs it on every push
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
