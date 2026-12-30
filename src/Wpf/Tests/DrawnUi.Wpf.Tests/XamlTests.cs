using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Markup;
using DrawnUi.Draw;
using DrawnUi.Wpf;
using Xunit;
using static DrawnUi.Wpf.Tests.UiThread;
using Command = System.Windows.Input.Command;

namespace DrawnUi.Wpf.Tests;

/// <summary>What a WPF developer writes in XAML works on drawn controls as on native ones.</summary>
public class XamlTests
{
    public class Model : INotifyPropertyChanged
    {
        string _name = "ann";
        bool _on;

        public event PropertyChangedEventHandler PropertyChanged;

        public string Name
        {
            get => _name;
            set
            {
                _name = value;
                Raise();
            }
        }

        public bool On
        {
            get => _on;
            set
            {
                _on = value;
                Raise();
            }
        }

        public List<string> Taps { get; } = new();

        public ICommand Tap => new Command(x => Taps.Add($"{x} {Thread.CurrentThread.ManagedThreadId}"));

        public string[] Items { get; } = ["a", "b", "c"];

        void Raise([CallerMemberName] string name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>Shows a drawn stack with this content in a window with these resources.</summary>
    static void Show(string resources, string content, Action<Window, Model> check, bool contextFirst = true) => OnUiThread(() =>
    {
        _ = new SkiaLabel(); // the XAML reader finds only loaded assemblies
        var window = (Window)XamlReader.Parse($$"""
            <Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
                    xmlns:s="clr-namespace:System;assembly=System.Runtime"
                    xmlns:draw="http://schemas.appomobi.com/drawnUi/2023/draw"
                    Width="400" Height="400" Left="-20000" Top="-20000" WindowStartupLocation="Manual"
                    ShowActivated="False" ShowInTaskbar="False">
                <Window.Resources>
                    {{resources}}
                </Window.Resources>
                <Grid x:Name="Panel">
                    <TextBox x:Name="Box" Text="typed" />
                    <draw:DrawnUiElement x:Name="Host">
                        <draw:SkiaStack x:Name="Root">
                            {{content}}
                        </draw:SkiaStack>
                    </draw:DrawnUiElement>
                </Grid>
            </Window>
            """);
        var model = new Model();
        if (contextFirst)
            window.DataContext = model;
        window.Show();
        Pump();
        check(window, model);
        window.Close();
        Pump();
    });

    static T Find<T>(Window window, string name) where T : class => (T)window.FindName(name);

    [Fact]
    public void Bindings_fill_when_the_context_comes_after_the_window_is_shown() => Show(
        "",
        """
        <draw:SkiaEditor x:Name="Editor" Text="{Binding Name, Mode=TwoWay, UpdateSourceTrigger=PropertyChanged}" />
        <draw:SkiaShape>
            <draw:SkiaLabel x:Name="A" Text="{Binding Name}" />
        </draw:SkiaShape>
        <draw:SkiaButton x:Name="B" Text="{Binding Name}" CommandTapped="{Binding Tap}" />
        """,
        (window, model) =>
        {
            var label = Find<SkiaLabel>(window, "A");
            var text = WpfTextProperty(label);

            // WPF gives up looking for a source a moment after the window is shown
            for (var i = 0; i < 12 && BindingOperations.GetBindingExpression(label, text).Status != BindingStatus.PathError; i++)
                Pump();
            Assert.Equal(BindingStatus.PathError, BindingOperations.GetBindingExpression(label, text).Status);

            window.DataContext = model;
            Assert.Equal("ann", label.Text);
            Assert.Equal("ann", Find<SkiaEditor>(window, "Editor").Text);
            Assert.Equal("ann", Find<SkiaButton>(window, "B").Text);
            Assert.NotNull(Find<SkiaButton>(window, "B").CommandTapped);

            model.Name = "bob";
            Assert.Equal("bob", label.Text);
            window.DataContext = new Model { Name = "eve", };
            Assert.Equal("eve", label.Text);
            window.DataContext = null;
            Assert.Null(label.BindingContext);
            window.DataContext = model;
            Assert.Equal("bob", label.Text);

            // a control with a context of its own keeps it for itself and what it holds
            var shape = (SkiaControl)label.Parent;
            shape.BindingContext = new Model { Name = "own", };
            Assert.Equal("own", label.Text);
            Assert.Equal("bob", Find<SkiaButton>(window, "B").Text);
        },
        contextFirst: false);

    static DependencyProperty WpfTextProperty(DependencyObject control)
    {
        var values = control.GetLocalValueEnumerator();
        while (values.MoveNext())
        {
            if (values.Current.Property.Name == "Text")
                return values.Current.Property;
        }

        return null;
    }

    [Fact]
    public void Screen_reader_texts_bind() => Show(
        "",
        """
        <draw:SkiaShape x:Name="Icon" AccessibilityRole="button" AccessibilityLabel="{Binding Name}" AccessibilityHint="{Binding Name, StringFormat='Opens {0}'}" />
        <draw:SkiaLabel x:Name="Own" Text="{Binding Name}" />
        """,
        (window, model) =>
        {
            var icon = Find<SkiaShape>(window, "Icon");
            Assert.Equal("ann", icon.AccessibilityLabel);
            Assert.Equal("Opens ann", icon.AccessibilityHint);
            model.Name = "bob";
            Assert.Equal("bob", icon.AccessibilityLabel);
            Assert.Equal("Opens bob", icon.AccessibilityHint);

            // unset, the control's own text stays its name
            Pump();
            Assert.Equal("bob", Find<SkiaLabel>(window, "Own").AccessibilityLabel);
        });

    [Fact]
    public void Window_styles_reach_drawn_controls() => Show(
        """
        <Style TargetType="{x:Type draw:SkiaLabel}">
            <Setter Property="TextColor" Value="Red" />
            <Setter Property="Margin" Value="1,2,3,4" />
            <Style.Triggers>
                <Trigger Property="Text" Value="hot">
                    <Setter Property="FontSize" Value="30" />
                </Trigger>
            </Style.Triggers>
        </Style>
        """,
        """<draw:SkiaShape><draw:SkiaLabel x:Name="A" Text="hot" /></draw:SkiaShape>""",
        (window, _) =>
        {
            var label = Find<SkiaLabel>(window, "A");
            Assert.Equal(1, label.TextColor.Red);
            Assert.Equal(4, label.Margin.Bottom);
            Assert.Equal(30, label.FontSize);
        });

    [Fact]
    public void Names_ancestors_and_dynamic_resources_resolve_in_parts_too() => Show(
        """<s:String x:Key="Word">one</s:String><Color x:Key="Accent">Red</Color>""",
        """
        <draw:SkiaLabel>
            <draw:TextSpan x:Name="Span1" Text="{Binding Text, ElementName=Box}" TextColor="{DynamicResource Accent}" />
            <draw:TextSpan x:Name="Span2" Text="{DynamicResource Word}" />
        </draw:SkiaLabel>
        <draw:SkiaShape x:Name="Shape" HeightRequest="20" BackgroundColor="{DynamicResource Accent}" CornerRadius="4">
            <draw:SkiaShape.Shadows>
                <draw:SkiaShadow x:Name="Shadow" Blur="2" Opacity="1" Color="{DynamicResource Accent}" />
            </draw:SkiaShape.Shadows>
            <draw:SkiaControl.VisualEffects>
                <draw:BlurEffect Amount="2" />
            </draw:SkiaControl.VisualEffects>
        </draw:SkiaShape>
        """,
        (window, _) =>
        {
            Assert.Equal("typed", Find<TextSpan>(window, "Span1").Text);
            Assert.Equal("one", Find<TextSpan>(window, "Span2").Text);
            Assert.Equal(1, Find<TextSpan>(window, "Span1").TextColor.Red);

            window.Resources["Word"] = "two";
            window.Resources["Accent"] = System.Windows.Media.Colors.Lime;
            var shape = Find<SkiaShape>(window, "Shape");
            Assert.Equal("two", Find<TextSpan>(window, "Span2").Text);
            Assert.Equal(1, shape.BackgroundColor.Green);
            Assert.Equal(1, Find<SkiaShadow>(window, "Shadow").Color.Green);
            Assert.Single(shape.Shadows);
            Assert.Single(shape.VisualEffects);
        });

    [Fact]
    public void Toggles_write_back() => Show("",
        """
        <draw:SkiaSwitch x:Name="Switch" IsToggled="{Binding On, Mode=TwoWay}" />
        <draw:SkiaCheckbox x:Name="Check" IsToggled="{Binding On, Mode=TwoWay}" />
        """,
        (window, model) =>
        {
            Find<SkiaSwitch>(window, "Switch").IsToggled = true;
            Assert.True(model.On);
            Assert.True(Find<SkiaCheckbox>(window, "Check").IsToggled);

            Find<SkiaCheckbox>(window, "Check").IsToggled = false;
            Assert.False(model.On);
            Assert.False(Find<SkiaSwitch>(window, "Switch").IsToggled);
        });

    [Fact]
    public void Cells_reach_the_window_and_leave_with_their_list() => Show("",
        """
        <draw:SkiaScroll x:Name="Scroll" HeightRequest="200">
            <draw:SkiaStack x:Name="List" ItemsSource="{Binding Items}">
                <draw:SkiaLayout.ItemTemplate>
                    <DataTemplate>
                        <draw:SkiaLayer HeightRequest="30">
                            <draw:SkiaLabel Text="{Binding DataContext.Name, RelativeSource={RelativeSource AncestorType={x:Type Window}}}" Tag="{Binding}" />
                        </draw:SkiaLayer>
                    </DataTemplate>
                </draw:SkiaLayout.ItemTemplate>
            </draw:SkiaStack>
        </draw:SkiaScroll>
        <draw:SkiaStack x:Name="Plain" ItemsSource="{Binding Items}">
            <draw:SkiaLayout.ItemTemplate>
                <DataTemplate><draw:SkiaLabel Text="{Binding}" /></DataTemplate>
            </draw:SkiaLayout.ItemTemplate>
        </draw:SkiaStack>
        """,
        (window, model) =>
        {
            var list = Find<SkiaLayout>(window, "List");
            Assert.Same(list, Find<SkiaScroll>(window, "Scroll").Content);
            Assert.Equal(3, list.RenderTree.Count);
            model.Name = "bob";
            foreach (var cell in list.RenderTree)
                Assert.Equal("bob", ((SkiaLabel)cell.Control.Views[0]).Text);

            var plain = Find<SkiaLayout>(window, "Plain");
            Assert.Equal(model.Items, plain.RenderTree.Select(x => ((SkiaLabel)x.Control).Text));
        });

    [Fact]
    public void A_disabled_parent_leaves_the_own_value_of_children() => Show("",
        """<draw:SkiaLayer x:Name="Parent"><draw:SkiaLabel x:Name="Child" Text="x" /></draw:SkiaLayer>""",
        (window, _) =>
        {
            Find<SkiaLayer>(window, "Parent").IsEnabled = false;
            Assert.True(Find<SkiaLabel>(window, "Child").IsEnabled);
            Find<SkiaLayer>(window, "Parent").IsEnabled = true;
            Assert.True(Find<SkiaLabel>(window, "Child").IsEnabled);
        });

    [Fact]
    public void Attached_commands_run_on_the_UI_thread_unless_disabled() => Show("",
        """
        <draw:SkiaShape x:Name="Shape" WidthRequest="100" HeightRequest="60" IsEnabled="{Binding On}"
                        draw:AddGestures.CommandTapped="{Binding Tap}" draw:AddGestures.CommandTappedParameter="shape"
                        draw:AddGestures.AnimationTapped="Ripple" />
        """,
        (window, model) =>
        {
            Click(window, 20, 20);
            Assert.Empty(model.Taps);

            model.On = true;
            Click(window, 20, 20);
            Assert.Equal([$"shape {Thread.CurrentThread.ManagedThreadId}"], model.Taps);
        });

    [Fact]
    public void A_multi_tap_command_runs_once_per_series() => Show("",
        """
        <draw:SkiaShape x:Name="Shape" WidthRequest="100" HeightRequest="60"
                        draw:AddGestures.CommandMultiTapped="{Binding Tap}" draw:AddGestures.CommandMultiTappedParameter="three"
                        draw:AddGestures.MultiTapCount="3" draw:AddGestures.MultiTapGapMs="5000" />
        """,
        (window, model) =>
        {
            Click(window, 20, 20);
            Click(window, 20, 20);
            Assert.Empty(model.Taps);

            Click(window, 20, 20);
            Click(window, 20, 20);
            Assert.Equal([$"three {Thread.CurrentThread.ManagedThreadId}"], model.Taps);
        });

    static void Click(Window window, float x, float y)
    {
        var canvas = Find<DrawnUiElement>(window, "Host").Canvas;
        canvas.HandleDesktopPointerDown(x, y, 400, 400);
        Pump();
        canvas.HandleDesktopPointerUp(x, y, 400, 400);
        Pump();
    }

    [Fact]
    public void A_removed_control_can_move_to_another_parent() => Show("",
        """
        <draw:SkiaLayer x:Name="First"><draw:SkiaLabel x:Name="Child" Text="x" /></draw:SkiaLayer>
        <draw:SkiaLayer x:Name="Second" Tag="second" />
        """,
        (window, _) =>
        {
            var child = Find<SkiaLabel>(window, "Child");
            Find<SkiaLayer>(window, "First").RemoveSubView(child);
            Assert.Null(((FrameworkContentElement)child).Parent);
            Find<SkiaLayer>(window, "Second").AddSubView(child);
            Assert.Same(Find<SkiaLayer>(window, "Second"), ((FrameworkContentElement)child).Parent);
        });
}
