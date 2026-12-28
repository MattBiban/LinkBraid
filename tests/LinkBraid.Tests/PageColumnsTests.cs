using System.Windows;
using System.Windows.Controls;
using LinkBraid.App;

namespace LinkBraid.Tests;

public class PageColumnsTests
{
    private static List<Rect> Places(double width, params (bool Left, double Height)[] parts) => Places(width, double.PositiveInfinity, parts);

    private static List<Rect> Places(double width, double visible, params (bool Left, double Height)[] parts)
    {
        List<Rect> places = [];
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var panel = new PageColumns { VisibleHeight = visible };
                foreach (var (left, height) in parts)
                {
                    var part = new Border { MinHeight = height, Visibility = height == 0 ? Visibility.Collapsed : Visibility.Visible };
                    PageColumns.SetIsLeft(part, left);
                    panel.Children.Add(part);
                }

                panel.Measure(new Size(width, double.PositiveInfinity));
                panel.Arrange(new Rect(0, 0, width, panel.DesiredSize.Height));
                places = [.. panel.Children.Cast<UIElement>().Select(c => new Rect(c.TranslatePoint(default, panel), c.RenderSize)), new Rect(panel.DesiredSize)];
            }
            catch (Exception e) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
        return places;
    }

    [Fact]
    public void A_normal_window_shows_everything_below_each_other_in_order()
    {
        var places = Places(900, (false, 100), (true, 300), (true, 200), (false, 250));
        Assert.All(places.SkipLast(1), p => Assert.Equal((0, 900), (p.Left, p.Width)));
        Assert.True(places[0].Bottom < places[1].Top && places[1].Bottom < places[2].Top && places[2].Bottom < places[3].Top);
        Assert.Equal(places[3].Bottom, places[^1].Height);
    }

    [Fact]
    public void A_wide_window_uses_two_columns_that_start_level_and_fill_the_width()
    {
        var places = Places(1760, (false, 100), (true, 300), (true, 200), (false, 250));
        Assert.Equal((0, 0, 1760), (places[0].Top, places[1].Top, places[0].Right));
        Assert.Equal(0, places[1].Left);
        Assert.True(places[1].Right < places[0].Left && places[1].Width > places[0].Width);
        Assert.Equal((places[1].Left, places[1].Width), (places[2].Left, places[2].Width));
        Assert.Equal((places[0].Left, places[0].Width), (places[3].Left, places[3].Width));
        Assert.True(places[3].Top < places[1].Bottom); // beside the graph, not below it
        Assert.Equal(places[2].Bottom, places[^1].Height);
    }

    [Theory]
    [InlineData(600, 616)] // 100 + the gap + 500
    [InlineData(1200, 720)] // a graph as tall as five cards would look odd
    public void The_graph_grows_until_both_columns_end_level(double cards, double graph)
    {
        var places = Places(1760, (false, 100), (true, 300), (false, cards - 100));
        Assert.Equal(graph, places[1].Height);
        Assert.Equal(cards + 16, places[^1].Height);
    }

    [Theory]
    [InlineData(800, 480)]
    [InlineData(400, 300)] // never smaller than it needs
    public void On_a_low_screen_the_graph_stays_in_view(double visible, double graph) =>
        Assert.Equal(graph, Places(1760, visible, (false, 600), (true, 300))[1].Height);

    [Fact]
    public void Without_anything_for_the_left_there_is_no_empty_half()
    {
        var places = Places(1760, (true, 0), (false, 100));
        Assert.Equal((0, 0, 1760), (places[1].Left, places[1].Top, places[1].Width));
    }
}
