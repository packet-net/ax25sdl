using Packet.Sdl.Explorer;

namespace Packet.Sdl.TlaCheck.Tests;

/// <summary>
/// The Management Data Link's meaning switch and its lockstep module
/// (packet-net/ax25sdl#158 PR 6; spec/tla/MdlMeaningInterface.md): how
/// TlaCheck rewrites them for a model directory, and what the committed
/// modules must keep for that to work.
/// </summary>
public class MdlLockstepTests
{
    private static readonly Lazy<string> RepoRoot = new(() =>
    {
        var d = new DirectoryInfo(Path.GetDirectoryName(typeof(MdlLockstepTests).Assembly.Location)!);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "spec-sdl"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("no spec-sdl/ in any ancestor of the test assembly");
    });

    private static string Template => File.ReadAllText(Path.Combine(RepoRoot.Value, "codegen", "src", "Packet.Sdl.TlaCheck", "MdlLockstepSemantics.tla"));

    [Fact]
    public void Lockstep_module_is_renamed_and_names_the_second_meaning_and_the_known_signatures()
    {
        var text = Tlc.MdlLockstepSemantics(Template, "MdlOther", ["Ready / XID_command_received / fx", "Negotiating / TM201_expiry / tm"]);
        text.Should().StartWith("--------------------------- MODULE Ax25MdlSemantics ---");
        text.Should().Contain("\nMA == INSTANCE Ax25MdlMeaning\n");
        text.Should().Contain("\nMB == INSTANCE MdlOther\n");
        text.Should().Contain("\nMdlLockstepKnown == {\"Ready / XID_command_received / fx\", \"Negotiating / TM201_expiry / tm\"}\n");
        text.Should().NotContain("MdlLockstepSemantics");
    }

    [Fact]
    public void Lockstep_module_with_nothing_known_keeps_an_empty_set()
    {
        Tlc.MdlLockstepSemantics(Template, "Ax25MdlMeaning", []).Should().Contain("\nMdlLockstepKnown == {}\n");
    }

    [Fact]
    public void A_template_without_its_marker_lines_is_refused()
    {
        var act = () => Tlc.MdlLockstepSemantics(Template.Replace("MdlLockstepKnown == {}", "MdlLockstepKnown == {\"x\"}", StringComparison.Ordinal), "M", []);
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void A_signature_that_would_break_the_set_literal_is_refused()
    {
        var act = () => Tlc.MdlLockstepSemantics(Template, "M", ["a \"quoted\" one"]);
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Mdl_semantics_names_the_default_meaning_once_so_another_can_be_selected()
    {
        var semantics = File.ReadAllText(Path.Combine(RepoRoot.Value, "spec", "tla", "Ax25MdlSemantics.tla"));
        var text = Tlc.SelectMeaning(semantics, "MdlOther", Tlc.DefaultMdlMeaning, "Ax25MdlSemantics.tla");
        text.Should().Contain("\nEXTENDS MdlOther\n");
        text.Should().NotContain("EXTENDS " + Tlc.DefaultMdlMeaning);
    }

    [Fact]
    public void Mdl_lockstep_configuration_checks_only_the_lockstep_invariant()
    {
        var cfg = MdlCheck.Config(new MdlOptions(), Phase.Lockstep);
        cfg.Should().Contain("INVARIANT LockstepAgree\nCONSTRAINT LockstepGo\n");
        cfg.Should().NotContain("NoStepViolation");
        cfg.Should().Contain("VIEW View");
    }

    [Fact]
    public void Data_link_configuration_sets_LockstepKnown_only_for_the_data_link_lockstep()
    {
        var o = new ExplorerOptions { TablesDir = Path.Combine(RepoRoot.Value, "spec", "json") };
        Tlc.Config(o, Phase.Lockstep, false).Should().Contain("LockstepKnown");
        Tlc.Config(o, Phase.Lockstep, false, dlLockstep: false).Should().NotContain("LockstepKnown");
    }
}
