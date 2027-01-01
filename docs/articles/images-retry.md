---
description: "Image loading and retry in DrawnUI: RetryLoading tries a failed picture again after 1 s, 4 s and 15 s, one timer per address, and failed images load again when the network is back. Same rules in .NET, React and Rust."
---

# Image loading and retry

A picture from the web can fail: weak signal, a busy server, a phone coming out of a tunnel. `SkiaImage` tries it again on its own.

## RetryLoading

After a failed load, the image waits 1 s, 4 s, 15 s, then 15 s between tries.

| Value | Meaning |
|-------|---------|
| `1` (default) | one more try |
| `N` | up to N more tries |
| `0` | no retry |
| `-1` | keep trying until the source changes |

# [.NET](#tab/net)

```xml
<draw:SkiaImage Source="https://example.com/banner.jpg" RetryLoading="-1" />
```

```csharp
new SkiaImage { Source = "https://example.com/banner.jpg", RetryLoading = -1 }
```

# [React](#tab/react)

```tsx
<SkiaImage Source="https://example.com/banner.jpg" RetryLoading={-1} />
```

# [Rust](#tab/rust)

```rust
SkiaImage::new("https://example.com/banner.jpg").retry_loading(-1)
```

---

- Every image showing the same address shares one timer and one request, so a list of 100 avatars of one person makes one try, not 100.
- A new source stops its retry at once.
- `Error` (`on_error` in Rust) comes once per failed try, `HasError` stays true until a try succeeds.

## Short repeats inside a load (.NET)

`RetryLoading` starts a new load after one has failed. Within each load DrawnUI for .NET also repeats a failed download by itself, up to 3 more times, 100, 200 and 400 ms apart. This covers short network drops, so the picture often arrives before the load counts as failed. Two settings control it for the whole app:

| Setting | Default | Meaning |
|---------|---------|---------|
| `SkiaImageManager.EnableHttpRetry` | `true` | repeat a failed download within the same load |
| `SkiaImageManager.HttpRetryMaxAttempts` | `3` | how many more times |

With the defaults a load sends up to 4 requests. For exactly one request per picture, turn both layers off:

```csharp
SkiaImageManager.EnableHttpRetry = false; // at startup

new SkiaImage
{
    Source = "https://example.com/banner.jpg",
    RetryLoading = 0
}
```

## Network back

Failed images load again when the device is back online, whatever `RetryLoading` says:

- **.NET MAUI**: when the connection returns.
- **Browser** (DrawnUi.React, DrawnUI for Rust on the web): on the browser's `online` event.
- **Rust desktop and phones**: the `retry_loading` timer does the work.

## Versions

DrawnUI for .NET 1.11.0.9 and 1.10.9.16, DrawnUi.React 1.7.0, DrawnUI for Rust 1.8.13 (online reload on the web since 1.8.12).

See also [Image controls](controls/images.md).
