using System.Text.Json;
using System.Text.RegularExpressions;
using Packet.Sdl.Render;

namespace Packet.Sdl.Render.Tests;

/// <summary>The whole-state drawings: one canvas per figure, for a web viewer.</summary>
public sealed partial class WholeTests
{
    [GeneratedRegex(" id=\"([^\"]*)\"")]
    private static partial Regex IdRe();

    [GeneratedRegex(@"url\(#([^)]*)\)")]
    private static partial Regex UrlRe();

    public static TheoryData<string> Stems() => GoldenTests.Stems();

    [Theory]
    [MemberData(nameof(Stems))]
    public void Ids_are_unique_and_carry_the_figure(string stem)
    {
        var w = GoldenTests.RenderWhole(stem);
        var ids = IdRe().Matches(w.Svg).Select(m => m.Groups[1].Value).ToList();
        ids.Should().Contain($"{w.Fig}-arrow");
        ids.Should().OnlyContain(id => id.StartsWith(w.Fig + "-", StringComparison.Ordinal));
        ids.Should().OnlyHaveUniqueItems();
        UrlRe().Matches(w.Svg).Select(m => m.Groups[1].Value).Should().OnlyContain(r => ids.Contains(r));
        w.Svg.Should().NotContain("id=\"arrow\"").And.NotContain("url(#arrow)");
    }

    [Theory]
    [MemberData(nameof(Stems))]
    public void Root_is_in_layout_units_and_names_the_figure(string stem)
    {
        var w = GoldenTests.RenderWhole(stem);
        using var doc = JsonDocument.Parse(w.Json);
        var vb = doc.RootElement.GetProperty("viewBox").EnumerateArray().Select(e => e.GetDouble()).ToList();
        string root = w.Svg[..w.Svg.IndexOf('\n', StringComparison.Ordinal)];
        root.Should().Contain($"data-figure=\"{w.Fig}\"");
        root.Should().NotContain("mm\"");
        root.Should().Contain($"width=\"{Svg.Fnum(vb[2])}\" height=\"{Svg.Fnum(vb[3])}\"");
        root.Should().Contain($"viewBox=\"{string.Join(" ", vb.Select(Svg.Fnum))}\"");
    }

    [Theory]
    [MemberData(nameof(Stems))]
    public void Every_event_has_an_anchor_in_the_svg(string stem)
    {
        var w = GoldenTests.RenderWhole(stem);
        var model = Model.Load(Renderer.YamlPath(GoldenTests.SpecSdl, stem));
        using var doc = JsonDocument.Parse(w.Json);
        doc.RootElement.GetProperty("figure").GetString().Should().Be(w.Fig);
        doc.RootElement.GetProperty("title").GetString().Should().Be(Names.FigureTitle(model));
        var anchors = doc.RootElement.GetProperty("anchors").EnumerateArray().ToList();
        int events = model.Transitions.Select(t => t.On).Distinct().Count() + model.SaveColumns.Count;
        anchors.Should().HaveCount(events);
        string kind = model.Subroutines ? "sub" : "ev";
        foreach (var a in anchors)
        {
            string id = a.GetProperty("id").GetString()!;
            id.Should().MatchRegex($"^{Regex.Escape(w.Fig)}-{kind}-[A-Za-z0-9_-]+$");
            w.Svg.Should().Contain($"<g id=\"{id}\">");
            a.GetProperty("w").GetDouble().Should().BePositive();
        }
    }

    [Fact]
    public void Timer_recovery_links_to_other_states_and_to_subroutines()
    {
        var w = GoldenTests.RenderWhole("data-link/timer_recovery");
        w.Fig.Should().Be("figc4.5");
        w.Svg.Should().Contain("<a href=\"#sdl-figc4.4\"><title>Data Link Connected State</title>");
        w.Svg.Should().Contain("<a href=\"#sdl-figc4.5\"><title>Data Link Timer Recovery State</title>");
        w.Svg.Should().Contain("<a href=\"#sdl-figc4.7-sub-Establish_Data_Link\"><title>Establish Data Link</title>");
        // A call whose text is not exactly a subroutine's label gets no link.
        w.Unlinked.Should().Contain("N(r) Recovery");
        w.Svg.Should().NotContain("N_r_Error_Recovery");
    }

    [Fact]
    public void Subroutine_starts_are_anchored_by_name()
    {
        var w = GoldenTests.RenderWhole("data-link/subroutines");
        w.Svg.Should().Contain("<g id=\"figc4.7-sub-Establish_Data_Link\">");
    }

    [Fact]
    public void Links_need_the_target_in_the_run()
    {
        var model = Model.Load(Renderer.YamlPath(GoldenTests.SpecSdl, "data-link/timer_recovery"));
        var w = Renderer.RenderWhole(Renderer.YamlPath(GoldenTests.SpecSdl, "data-link/timer_recovery"),
            GoldenTests.Pal.Value, LinkIndex.Build([model]));
        w.Svg.Should().Contain("href=\"#sdl-figc4.5\"");
        w.Svg.Should().NotContain("href=\"#sdl-figc4.4\"").And.NotContain("-sub-");
    }

    [Theory]
    [InlineData("I_received", "I_received")]
    [InlineData("save:DL_DATA_request", "save_DL_DATA_request")]
    [InlineData("N(r) x", "N_r__x")]
    public void Id_parts_are_sanitised(string name, string want) => Renderer.IdPart(name).Should().Be(want);
}
