using Churchie.Core.Models;
using Churchie.Core.Services;

namespace Churchie.Core.Tests;

/// <summary>Which screen the projector window opens on.</summary>
public class ProjectorScreenTests
{
    private static readonly ScreenInfo Laptop = new(@"\\.\DISPLAY1", 0, 0, 1366, 768, IsMain: true);
    private static readonly ScreenInfo Projector = new(@"\\.\DISPLAY2", 1366, 0, 1920, 1080, IsMain: false);
    private static readonly ScreenInfo Tv = new("SAMSUNG", -1280, 0, 1280, 720, IsMain: false);

    [Fact]
    public void Automatic_picks_the_screen_that_isnt_the_main_one_whatever_the_order()
    {
        // The reported problem: the computer listed the projector first, and "screen 2" was the laptop.
        Assert.Equal(0, ProjectorScreens.Choose(new[] { Projector, Laptop }, saved: null));
        Assert.Equal(1, ProjectorScreens.Choose(new[] { Laptop, Projector }, saved: null));
    }

    [Fact]
    public void With_one_screen_the_only_screen_is_used()
    {
        Assert.Equal(0, ProjectorScreens.Choose(new[] { Laptop }, saved: null));
    }

    [Fact]
    public void With_no_screens_there_is_nothing_to_choose()
    {
        Assert.Equal(-1, ProjectorScreens.Choose(Array.Empty<ScreenInfo>(), saved: null));
    }

    [Fact]
    public void If_the_computer_doesnt_say_which_screen_is_main_the_second_is_used()
    {
        var screens = new[] { Laptop with { IsMain = false }, Projector };
        Assert.Equal(1, ProjectorScreens.Choose(screens, saved: null));
    }

    [Fact]
    public void A_picked_screen_is_found_again_wherever_it_comes_in_the_list()
    {
        var saved = ProjectorScreens.Remember(Tv);

        Assert.Equal(2, ProjectorScreens.Choose(new[] { Laptop, Projector, Tv }, saved));
        Assert.Equal(0, ProjectorScreens.Choose(new[] { Tv, Laptop, Projector }, saved));
    }

    [Fact]
    public void A_picked_screen_moved_on_the_desktop_is_still_found_by_its_name()
    {
        var saved = ProjectorScreens.Remember(Tv);
        var movedToTheRight = Tv with { X = 1366 };

        Assert.Equal(1, ProjectorScreens.Choose(new[] { Laptop, movedToTheRight }, saved));
    }

    [Fact]
    public void Two_screens_with_the_same_name_are_told_apart_by_their_place()
    {
        var left = new ScreenInfo("DELL P2419H", -1920, 0, 1920, 1080, false);
        var right = new ScreenInfo("DELL P2419H", 1366, 0, 1920, 1080, false);

        Assert.Equal(2, ProjectorScreens.Choose(new[] { Laptop, left, right }, ProjectorScreens.Remember(right)));
    }

    [Fact]
    public void A_picked_screen_that_isnt_plugged_in_falls_back_to_automatic()
    {
        var saved = ProjectorScreens.Remember(Tv);

        Assert.Equal(-1, ProjectorScreens.Find(new[] { Laptop, Projector }, saved));
        Assert.Equal(1, ProjectorScreens.Choose(new[] { Laptop, Projector }, saved));
    }

    [Fact]
    public void The_main_screen_can_still_be_picked_on_purpose()
    {
        Assert.Equal(0, ProjectorScreens.Choose(new[] { Laptop, Projector }, ProjectorScreens.Remember(Laptop)));
    }

    [Fact]
    public void A_screen_without_a_name_is_recognised_only_by_its_place()
    {
        var nameless = new ScreenInfo("", 1366, 0, 1920, 1080, false);
        var saved = ProjectorScreens.Remember(nameless);

        Assert.Equal(1, ProjectorScreens.Find(new[] { Laptop, nameless }, saved));
        Assert.Equal(-1, ProjectorScreens.Find(new[] { Laptop, nameless with { X = -1920 } }, saved));
    }

    [Fact]
    public void The_ministers_timer_goes_on_a_third_screen()
    {
        var screens = new[] { Laptop, Projector, Tv };
        var projector = ProjectorScreens.Choose(screens, saved: null);

        Assert.Equal(1, projector);
        Assert.Equal(2, ProjectorScreens.ChooseForMinister(screens, saved: null, projector));
    }

    [Fact]
    public void With_only_a_laptop_and_a_projector_the_ministers_timer_gets_a_window()
    {
        var screens = new[] { Laptop, Projector };

        Assert.Equal(-1, ProjectorScreens.ChooseForMinister(screens, saved: null, projector: 1));
    }

    [Fact]
    public void The_ministers_screen_can_be_picked_but_never_takes_the_projectors()
    {
        var screens = new[] { Laptop, Projector, Tv };

        Assert.Equal(0, ProjectorScreens.ChooseForMinister(screens, ProjectorScreens.Remember(Laptop), projector: 1));
        Assert.Equal(2, ProjectorScreens.ChooseForMinister(screens, ProjectorScreens.Remember(Projector), projector: 1));
    }

    [Fact]
    public void Labels_show_friendly_names_but_not_windows_internal_ones()
    {
        Assert.Equal("Screen 1: 1366×768 (main)", ProjectorScreens.Label(Laptop, 1));
        Assert.Equal("Screen 3: SAMSUNG, 1280×720", ProjectorScreens.Label(Tv, 3));
    }

    [Fact]
    public void Old_settings_files_open_with_the_automatic_choice()
    {
        var folder = Directory.CreateTempSubdirectory("churchie-screens").FullName;
        try
        {
            // Version 0.8.0 saved a place in the list, which could point at the laptop's own screen.
            var path = Path.Combine(folder, "settings.json");
            File.WriteAllText(path, """{ "outputScreenIndex": 1, "versesPerSlide": 2 }""");

            var settings = SettingsStore.Load(path);

            Assert.Null(settings.ProjectorScreen);
            Assert.Equal(2, settings.VersesPerSlide); // the rest still loads

            settings.ProjectorScreen = ProjectorScreens.Remember(Tv);
            SettingsStore.Save(path, settings);
            var again = SettingsStore.Load(path).ProjectorScreen!;
            Assert.Equal(("SAMSUNG", -1280, 0), (again.Name, again.X, again.Y));
        }
        finally { Directory.Delete(folder, true); }
    }
}
