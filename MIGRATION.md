# Migrating from XamlAnimatedGif to GifBolt (WPF)

GifBolt.Wpf exposes the same API as [XamlAnimatedGif](https://github.com/XamlAnimatedGif/XamlAnimatedGif):
same namespace (`XamlAnimatedGif`), same XML namespace URI, same attached
properties, routed events and `Animator`. In most projects only the package
reference changes.

## Steps

1. Replace the `XamlAnimatedGif` package reference with `GifBolt.Wpf`.
2. Make sure `GifBolt.Native.dll` (x64) sits next to your executable.
3. Build. XAML and code-behind stay as they are.

## What is supported

| XamlAnimatedGif | GifBolt |
|---|---|
| `SourceUri`, `SourceStream`, `RepeatBehavior`, `AutoStart`, `CacheFramesInMemory`, `AnimateInDesignMode` | same |
| `Animator` attached property (`Pause`, `Play`, `Rewind`, `GotoFrame`, `IsPaused`, `IsComplete`, `CurrentFrameIndex`, `FrameCount`, `CurrentFrameChanged`, `AnimationStarted`, `AnimationCompleted`) | same |
| `Loaded`, `Error`, `DownloadProgress`, `AnimationStarted`, `AnimationCompleted` routed events (with `Add…Handler` / `Remove…Handler`) | same |
| `DownloadCacheLocation` | same |
| `http(s)://`, `pack://` and `file` sources, streams | same |

## GifBolt additions

- `AnimationBehavior.RenderMode` (`WriteableBitmap` or `D3DImage`)
- `AnimationBehavior.ScalingFilter`
- `AnimationBehavior.FpsText`

## Breaking changes from earlier GifBolt versions

- `GifBolt.Wpf.AnimationBehavior` moved to the `XamlAnimatedGif` namespace.
- `SourceUri` is now a `Uri`, not a `string`.
- `RepeatBehavior` is now `System.Windows.Media.Animation.RepeatBehavior`, not a string.

## Verification

`tests/GifBolt.Wpf.Specs` runs Gherkin scenarios against this API on
Windows in CI.
