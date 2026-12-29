using System.ComponentModel;
using DrawnUi.Draw;
using Xunit;

namespace DrawnUi.Net.Tests;

/// <summary>ObserveBindingContext follows the current context only: a recycled cell must not show an earlier item.</summary>
public class ObserveBindingContextTests
{
    private sealed class Item : INotifyPropertyChanged
    {
        private string _title;

        public Item(string title) => _title = title;

        public string Title
        {
            get => _title;
            set
            {
                _title = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Title)));
            }
        }

        public int Listeners => PropertyChanged?.GetInvocationList().Length ?? 0;

        public event PropertyChangedEventHandler PropertyChanged;
    }

    private static (SkiaLabel Label, List<string> Calls) Create()
    {
        var calls = new List<string>();
        var label = new SkiaLabel().ObserveBindingContext<SkiaLabel, Item>((me, vm, prop) =>
        {
            calls.Add($"{prop}:{vm.Title}");
            me.Text = vm.Title;
        });
        return (label, calls);
    }

    [Fact]
    public void AnEarlierItemNoLongerWritesIntoTheCell()
    {
        var (label, calls) = Create();
        var a = new Item("A");
        var b = new Item("B");
        label.BindingContext = a;
        label.BindingContext = b;
        calls.Clear();

        a.Title = "A2";
        Assert.Empty(calls);
        Assert.Equal("B", label.Text);

        b.Title = "B2";
        Assert.Equal(new[] { "Title:B2" }, calls);
    }

    [Fact]
    public void ReturningItemsAreHeardOnce()
    {
        var (label, calls) = Create();
        var a = new Item("A");
        var b = new Item("B");
        foreach (var item in new[] { a, b, a, b, a })
            label.BindingContext = item;
        Assert.Equal(new[] { "BindingContext:A", "BindingContext:B", "BindingContext:A", "BindingContext:B", "BindingContext:A" }, calls);
        calls.Clear();

        a.Title = "A2";
        Assert.Equal(new[] { "Title:A2" }, calls);
        Assert.Equal(0, b.Listeners);
    }

    [Fact]
    public void ADisposedCellStopsListening()
    {
        var (label, _) = Create();
        var a = new Item("A");
        label.BindingContext = a;
        Assert.Equal(1, a.Listeners);

        label.Dispose();
        for (var i = 0; i < 300 && a.Listeners > 0; i++)
            Thread.Sleep(20); // the cleanup of a control without a canvas runs a little later
        Assert.Equal(0, a.Listeners);
    }
}
