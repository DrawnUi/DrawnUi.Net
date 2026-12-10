using DrawnUi.Draw;
using Xunit;

namespace DrawnUi.Net.Tests;

[CollectionDefinition("Fullscreen", DisableParallelization = true)]
public class FullscreenCollection { }

/// <summary>Super.SetFullscreen goes to the host; the host's reports raise FullscreenChanged once per change.</summary>
[Collection("Fullscreen")]
public class FullscreenTests
{
    [Fact]
    public void HostAppliesRequests_ChangesAreReportedOnce()
    {
        var events = new List<bool>();
        var asked = new List<bool>();
        EventHandler<bool> handler = (_, on) => events.Add(on);
        var previousHost = Super.FullscreenHost;
        Super.ReportFullscreen(false);
        Super.FullscreenChanged += handler;
        try
        {
            // a host that applies at once, as a desktop window does
            Super.FullscreenHost = on => { asked.Add(on); Super.ReportFullscreen(on); };

            Super.SetFullscreen(true);
            Assert.True(Super.IsFullscreen);
            Super.SetFullscreen(true); // already there: no event
            Super.ReportFullscreen(false); // the user left (Esc)
            Assert.False(Super.IsFullscreen);
            Super.SetFullscreen(false); // already out: no event

            Assert.Equal(new[] { true, true, false }, asked);
            Assert.Equal(new[] { true, false }, events);

            // a refused request reports the state the page stayed in: no change, no event
            Super.FullscreenHost = on => Super.ReportFullscreen(false);
            Super.SetFullscreen(true);
            Assert.False(Super.IsFullscreen);
            Assert.Equal(2, events.Count);

            // no host (phones, headless): nothing happens
            Super.FullscreenHost = null;
            Super.SetFullscreen(true);
            Assert.False(Super.IsFullscreen);
        }
        finally
        {
            Super.FullscreenChanged -= handler;
            Super.FullscreenHost = previousHost;
            Super.ReportFullscreen(false);
        }
    }
}
