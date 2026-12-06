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
| GifBolt | 1 | 7.7 | 2.0 % | 1.7 | 66.7 | 48 |
| XamlAnimatedGif | 1 | 7.9 | 6.5 % | 6.6 | 64.3 | 46 |
| GifBolt | 8 | 61.5 | 7.3 % | 13.6 | 120.0 | 106 |
| XamlAnimatedGif | 8 | 62.3 | 39.8 % | 51.8 | 76.1 | 55 |
| GifBolt | 32 | 244.2 | 34.8 % | 54.0 | 301.1 | 285 |
| XamlAnimatedGif | 32 | 247.9 | 143.5 % | 205.8 | 115.0 | 95 |

Same frame rate; GifBolt uses about 3 to 4 times less CPU and allocates about
4 times less, and uses 2 to 3 times more memory (native frame cache).
A shared CI runner is noisy: treat the ratios as indicative.
