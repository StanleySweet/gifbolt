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
| GifBolt | 1 | 7.9 | 2.2 % | 1.8 | 66.8 | 49 |
| XamlAnimatedGif | 1 | 7.9 | 3.0 % | 6.6 | 64.2 | 45 |
| GifBolt | 8 | 62.4 | 7.6 % | 13.7 | 119.1 | 99 |
| XamlAnimatedGif | 8 | 62.3 | 23.4 % | 52.3 | 74.1 | 55 |
| GifBolt | 32 | 249.0 | 20.4 % | 54.3 | 316.4 | 257 |
| XamlAnimatedGif | 32 | 251.9 | 96.2 % | 210.3 | 118.7 | 96 |

Same frame rate; GifBolt uses about 3 to 5 times less CPU and allocates about
4 times less, and uses 2 to 3 times more memory (native frame cache).
A shared CI runner is noisy: treat the ratios as indicative.
