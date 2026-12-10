---
title: Smooth Recycled Lists
description: The DrawnUI setup for recycled lists that scroll smoothly - contacts, feeds and endless feeds, with code you can copy.
categories: [MAUI, DrawnUI]
tags: [drawnui, lists, recycled-cells, performance, loadmore]
---

# Smooth Recycled Lists

DrawnUI 1.11 lists scroll up to 66% smoother. On a mid-range Android phone, the same flings through an endless feed show 914 frames instead of 549. This page is the setup that gives you that, in three common cases.

## Recipe

1. **DrawnUI 1.11.0.5 or later** (1.10.9.12 or later on .NET 9 and 10).
2. **Accelerated canvas:** `RenderingMode = RenderingModeType.Accelerated`.
3. **One `SkiaScroll` with one templated `SkiaStack`** inside.
4. **`RecyclingTemplate = Enabled`:** a small pool of rows is reused while you scroll.
5. **Measure strategy:** `MeasureFirst` when every row has the same height, `MeasureVisible` when heights differ.
6. **Rows built once:** a `SkiaDynamicDrawnCell` creates its controls in the constructor and only sets their properties in `SetContent`.
7. **Row cache:** `UseCache = Image`, or `GPU` in the browser.
8. **Feeds:** `LoadMoreCommand` on the scroll, one `AddRange` per page.

With this setup the list binds, measures and draws each row ahead of the scroll, so every frame only shows rows that are ready.

## Contacts: rows of same height

```csharp
public record Contact(string Name, string Phone);

public class ContactsPage : ContentPage
{
    public ContactsPage()
    {
        // 100 000 contacts: bind them all, only the rows on screen exist
        var contacts = Enumerable.Range(1, 100_000)
            .Select(i => new Contact($"Contact {i}", $"+1 555 {i:000000}"))
            .ToList();

        Content = new Canvas
        {
            RenderingMode = RenderingModeType.Accelerated,
            Gestures = GesturesMode.Enabled,
            Content = new SkiaScroll
            {
                Content = new SkiaStack
                {
                    ItemsSource = contacts,
                    RecyclingTemplate = RecyclingTemplate.Enabled,
                    MeasureItemsStrategy = MeasuringStrategy.MeasureFirst, // every row takes the first row's height
                    ItemTemplate = new DataTemplate(() => new ContactCell()),
                }
            }.Fill()
        };
    }
}

public class ContactCell : SkiaDynamicDrawnCell
{
    SkiaLabel _name, _phone;

    public ContactCell()
    {
        HorizontalOptions = LayoutOptions.Fill;
        Padding = new Thickness(16, 10);
        BackgroundColor = Color.Parse("#111827");
        UseCache = OperatingSystem.IsBrowser() ? SkiaCacheType.GPU : SkiaCacheType.Image;

        Children = new List<SkiaControl>
        {
            new SkiaStack
            {
                Spacing = 2,
                Children = new List<SkiaControl>
                {
                    new SkiaLabel { FontSize = 16, TextColor = Colors.White }.Assign(out _name),
                    new SkiaLabel { FontSize = 13, TextColor = Color.Parse("#94A3B8") }.Assign(out _phone),
                }
            }
        };
    }

    protected override void SetContent(object ctx)
    {
        base.SetContent(ctx);
        if (ctx is Contact contact)
        {
            _name.Text = contact.Name;
            _phone.Text = contact.Phone;
        }
    }
}
```

The page is .NET MAUI. On Blazor, WPF and OpenTK put the same `SkiaScroll` into that platform's DrawnUI canvas.

## Feed: rows of different heights

Text that wraps to a different number of lines gives every row its own height. Two lines change from the contacts list:

```csharp
MeasureItemsStrategy = MeasuringStrategy.MeasureVisible, // rows on screen first, the rest in the background
ItemTemplate = new DataTemplate(() => new PostCell()),
```

```csharp
public record Post(string Author, string Text);

public class PostCell : SkiaDynamicDrawnCell
{
    SkiaLabel _author, _text;

    public PostCell()
    {
        HorizontalOptions = LayoutOptions.Fill;
        Padding = new Thickness(16, 12);
        BackgroundColor = Color.Parse("#111827");
        UseCache = OperatingSystem.IsBrowser() ? SkiaCacheType.GPU : SkiaCacheType.Image;

        Children = new List<SkiaControl>
        {
            new SkiaStack
            {
                Spacing = 6,
                Children = new List<SkiaControl>
                {
                    new SkiaLabel { FontSize = 15, FontAttributes = FontAttributes.Bold, TextColor = Colors.White }.Assign(out _author),
                    new SkiaLabel { FontSize = 14, TextColor = Color.Parse("#CBD5E1") }.Assign(out _text), // wraps: the row grows with it
                }
            }
        };
    }

    protected override void SetContent(object ctx)
    {
        base.SetContent(ctx);
        if (ctx is Post post)
        {
            _author.Text = post.Author;
            _text.Text = post.Text;
        }
    }
}
```

## Endless feed

The scroll asks for the next page when the reader gets close to the end. Add the whole page in one change:

```csharp
using AppoMobi.Specials; // ObservableRangeCollection

public class FeedPage : ContentPage
{
    readonly ObservableRangeCollection<Post> _posts = new();
    int _loading; // 1 while a page loads

    public FeedPage()
    {
        Content = new Canvas
        {
            RenderingMode = RenderingModeType.Accelerated,
            Gestures = GesturesMode.Enabled,
            Content = new SkiaScroll
            {
                LoadMoreOffset = 1500, // points before the end: about two phone screens ahead
                LoadMoreCommand = new Command(() => _ = LoadMoreAsync()),
                Content = new SkiaStack
                {
                    ItemsSource = _posts,
                    RecyclingTemplate = RecyclingTemplate.Enabled,
                    MeasureItemsStrategy = MeasuringStrategy.MeasureVisible,
                    ItemTemplate = new DataTemplate(() => new PostCell()),
                }
            }.Fill()
        };

        _ = LoadMoreAsync();
    }

    async Task LoadMoreAsync()
    {
        if (Interlocked.Exchange(ref _loading, 1) == 1)
            return; // a page is already loading
        var page = await MyApi.GetPostsAsync(skip: _posts.Count, take: 50);
        _posts.AddRange(page); // one change for the whole page
        Volatile.Write(ref _loading, 0);
    }
}
```

A fling toward the end asks for the next page as it starts, not when it arrives: the scroll works out where the fling will stop and how far it travels while a page loads, so the page is there before the list gets to the end. It times each page itself, from the `LoadMoreCommand` call to the content changing. When you know how long your pages take, set it with `LoadMoreLatencyMs` (DrawnUI 1.11.0.6 or later, 1.10.9.14 on .NET 9 and 10; 0, the default, uses the measured time):

```csharp
new SkiaScroll
{
    LoadMoreOffset = 1500,
    LoadMoreLatencyMs = 800, // a page takes about 0.8 s to arrive
    LoadMoreCommand = new Command(() => _ = LoadMoreAsync()),
}
```

`LoadMoreCommand` runs on the drawing thread, and a collection bound only to DrawnUI controls can change from any thread: the list applies the change in its next frame. If the handler touches MAUI views, or the same collection is bound to a MAUI control, go to the main thread first (`MainThread.BeginInvokeOnMainThread`).

## In the browser

Blazor and pure WebAssembly run on one thread, so each new row is drawn in the frame that shows it. There a `GPU` row cache draws about twice the frames of `Image`. The `OperatingSystem.IsBrowser()` line in the cells above picks the right one on every platform.

## Checklist when a list stutters

- **Release build.** Debug builds draw much slower; judge smoothness in Release.
- **Accelerated canvas.** `RenderingMode = RenderingModeType.Accelerated` on the canvas.
- **Right strategy.** `MeasureFirst` only when every row really has the same height; a taller row is cut to the first row's height. Otherwise `MeasureVisible`.
- **One cache, on the row.** `UseCache` on the cell itself (`Image`, `GPU` in the browser); the controls inside need none, unless one animates on its own (a spinner): give that one its own cache, or keep it outside the row.
- **Nothing created on bind.** Build the row's controls in the constructor; `SetContent` only sets text, colors and sources.
- **Big data.** Bind 100 000 items directly: above 300 the list keeps only a window of them in work.
- **Many small rows** (a phone book with dozens on screen): try `SkiaCachedStack`, see [Scrolling Lists](lists.md#which-setup-for-which-content).

## Run it

- **Hello app:** the [Recycled cells](https://github.com/DrawnUi/DrawnUi.Net/blob/main/src/Shared/Samples/Hello.Shared/Pages/CellsPage.cs) and [Uneven cells](https://github.com/DrawnUi/DrawnUi.Net/blob/main/src/Shared/Samples/Hello.Shared/Pages/UnevenCellsPage.cs) screens use this setup, for .NET MAUI, Blazor, WPF and OpenTK. Try them in your browser at [helloblazor.drawnui.net](https://helloblazor.drawnui.net).
- **More:** [Scrolling Lists](lists.md) explains every list setup, [Recycled Cells](../advanced/recycled-cells.md) goes deep into cells, and the [News Feed tutorial](../news-feed-tutorial.md) builds a full feed with images.

## Measured

| Endless feed, frames shown while flinging | DrawnUI 1.10 | DrawnUI 1.11 |
|---|---|---|
| Rows of different heights | 549 | 914 (66% more) |
| Rows of same height | 523 | 730 (40% more) |

Mid-range Android phone (Mali-G57 GPU, 90 Hz screen), Release build, rich rows with 1 to 4 lines of text loaded 50 at a time, 16 flings, `Image` row cache.
