using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Markup;
using DrawnUi.Draw;
using DrawnUi.Wpf;
using Xunit;
using static DrawnUi.Wpf.Tests.UiThread;

namespace DrawnUi.Wpf.Tests;

/// <summary>A list whose cells come from a DataTemplate written in WPF XAML works as one with a C# template.</summary>
public class ListTemplateTests
{
    public class Item(int index, bool sameHeight) : INotifyPropertyChanged
    {
        string _name = $"Item {index}";

        public event PropertyChangedEventHandler PropertyChanged;

        public int Index { get; } = index;

        /// <summary>Rows of different heights, except where the list takes the first one for all.</summary>
        public double Height => sameHeight ? 40 : 30 + Index % 4 * 15;

        public string Name
        {
            get => _name;
            set
            {
                _name = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
            }
        }
    }

    [Theory]
    [InlineData("MeasureAll", false)]
    [InlineData("MeasureFirst", false)]
    [InlineData("MeasureVisible", false)]
    [InlineData("MeasureAll", true)]
    [InlineData("MeasureFirst", true)]
    [InlineData("MeasureVisible", true)]
    public void Rows_show_their_items(string strategy, bool code) => OnUiThread(() =>
    {
        var same = strategy == "MeasureFirst";
        var items = new ObservableCollection<Item>(Enumerable.Range(0, 200).Select(i => new Item(i, same)));
        var window = (Window)XamlReader.Parse($$"""
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    xmlns:draw="clr-namespace:DrawnUi.Draw;assembly=DrawnUi.Wpf"
                    xmlns:wpf="clr-namespace:DrawnUi.Wpf;assembly=DrawnUi.Wpf"
                    Width="300" Height="400" Left="-20000" Top="-20000" WindowStartupLocation="Manual"
                    ShowActivated="False" ShowInTaskbar="False">
                <wpf:DrawnUiElement x:Name="Host">
                    <draw:SkiaScroll HorizontalOptions="Fill" VerticalOptions="Fill">
                        <draw:SkiaStack ItemsSource="{Binding}" MeasureItemsStrategy="{{strategy}}" Spacing="2">
                            <draw:SkiaLayout.ItemTemplate>
                                <DataTemplate>
                                    <draw:SkiaLayer HeightRequest="{Binding Height}">
                                        <draw:SkiaLabel Text="{Binding Name}" />
                                    </draw:SkiaLayer>
                                </DataTemplate>
                            </draw:SkiaLayout.ItemTemplate>
                        </draw:SkiaStack>
                    </draw:SkiaScroll>
                </wpf:DrawnUiElement>
            </Window>
            """);
        if (code)
        {
            ((SkiaLayout)((SkiaScroll)((DrawnUiElement)window.FindName("Host")).Content).Content).ItemTemplate = new DrawnUi.Draw.DataTemplate(() =>
            {
                var row = new SkiaLayer { Children = { new SkiaLabel(), }, };
                row.ApplyingBindingContext += (_, _) =>
                {
                    if (row.BindingContext is Item item)
                    {
                        row.HeightRequest = item.Height;
                        ((SkiaLabel)row.Views[0]).Text = item.Name;
                        item.PropertyChanged += (_, _) =>
                        {
                            if (row.BindingContext == item)
                                ((SkiaLabel)row.Views[0]).Text = item.Name;
                        };
                    }
                };
                return row;
            });
        }
        window.DataContext = items;
        window.Show();
        Pump();

        var scroll = (SkiaScroll)((DrawnUiElement)window.FindName("Host")).Content;
        var list = (SkiaLayout)scroll.Content;
        CheckRows(list, items, 0);

        items[1].Name = "Renamed";
        Pump();
        CheckRows(list, items, 0);

        items.Insert(0, new Item(500, same));
        items.Add(new Item(501, same));
        Pump();
        // a row added above keeps the place on screen, unless every row is measured
        CheckRows(list, items, strategy == "MeasureAll" ? 0 : 1);

        scroll.ScrollToIndex(items.Count - 1, false);
        for (var i = 0; i < 20 && list.LastVisibleIndex < items.Count - 1; i++)
            Pump();

        CheckRows(list, items, items.Count - 1);
        window.Close();
        Pump();
    });

    static void CheckRows(SkiaLayout list, IList<Item> items, int expected)
    {
        Assert.True(list.FirstVisibleIndex <= expected && list.LastVisibleIndex >= expected,
            $"{expected} is not among {list.FirstVisibleIndex}..{list.LastVisibleIndex}");

        var rows = list.RenderTree.Select(node => (SkiaLayout)node.Control).ToList();
        Assert.True(rows.Count > 3, $"{rows.Count} rows drawn");
        foreach (var row in rows)
        {
            var item = Assert.IsType<Item>(row.BindingContext);
            Assert.Equal(item.Name, ((SkiaLabel)row.Views[0]).Text);
            Assert.Equal(item.Height, row.HeightRequest);
        }

        Assert.Contains(rows, row => ReferenceEquals(row.BindingContext, items[expected]));
    }
}
