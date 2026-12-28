using System.Windows;
using System.Windows.Controls;
using LinkBraid.App;

namespace LinkBraid.Tests;

public class CardPanelTests
{
    [Theory]
    [InlineData(1, 300)]
    [InlineData(2, 700)]
    [InlineData(3, 700)]
    [InlineData(4, 1000)]
    [InlineData(5, 1000)]
    [InlineData(5, 250)] // a small window at 200% scaling
    public void Cards_never_overlap_or_leave_the_window(int count, double width) => OnUiThread(() =>
    {
        var panel = new CardPanel();
        for (var i = 0; i < count; i++) panel.Children.Add(new Border { Height = 150 + 20 * i });
        panel.Measure(new Size(width, double.PositiveInfinity));
        panel.Arrange(new Rect(0, 0, width, panel.DesiredSize.Height));

        var places = panel.Children.Cast<UIElement>().Select(c => new Rect(c.TranslatePoint(default, panel), c.RenderSize)).ToList();
        foreach (var place in places)
        {
            Assert.True(place.Left >= 0 && place.Right <= width + 0.01 && place.Bottom <= panel.DesiredSize.Height + 0.01);
            foreach (var other in places.Where(o => o != place)) Assert.True(Rect.Intersect(place, other) is { IsEmpty: true } or { Width: 0 } or { Height: 0 });
        }
    });

    [Fact]
    public void Two_cards_sit_side_by_side_in_a_normal_window() => OnUiThread(() =>
    {
        var panel = new CardPanel();
        panel.Children.Add(new Border { Height = 100 });
        panel.Children.Add(new Border { Height = 100 });
        panel.Measure(new Size(700, double.PositiveInfinity));
        Assert.Equal(100, panel.DesiredSize.Height);
    });

    private static void OnUiThread(Action test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception e) { failure = e; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
    }
}
