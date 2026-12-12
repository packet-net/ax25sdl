using Packet.Sdl.CodeGen.Tla;

namespace Packet.Sdl.CodeGen.Tests;

/// <summary>
/// The TLA+ tables modules are generated, never hand-written: these tests fail
/// when a committed spec/tla module (Ax25DataLinkTables.tla, Ax25MdlTables.tla,
/// Ax25LmTables.tla) is not exactly what the emitter renders from the
/// committed spec/json, so the model TLC checks
/// cannot drift from the figures. Fix a failure by regenerating
/// (<c>dotnet run --project codegen/src/Packet.Sdl.CodeGen -- --tla</c>),
/// never by editing the .tla file.
/// </summary>
public class TlaEmitterTests
{
    public static TheoryData<string> Machines()
    {
        var data = new TheoryData<string>();
        foreach (var (machine, _) in TlaEmitter.Machines) data.Add(machine);
        return data;
    }

    [Theory]
    [MemberData(nameof(Machines))]
    public void Committed_tla_tables_match_a_fresh_render_of_spec_json(string machine)
    {
        var root = FindRepoRoot();
        var fresh = TlaEmitter.EmitFromJsonDir(Path.Combine(root, "spec", "json"), machine);
        var file = TlaEmitter.FileNameFor(machine);
        var committed = File.ReadAllText(Path.Combine(root, "spec", "tla", file));
        committed.Should().Be(fresh,
            $"spec/tla/{file} is generated from spec/json; regenerate it with `dotnet run --project codegen/src/Packet.Sdl.CodeGen -- --tla`");
    }

    [Theory]
    [MemberData(nameof(Machines))]
    public void Every_transition_and_subroutine_path_of_the_json_appears_in_the_module(string machine)
    {
        var root = FindRepoRoot();
        var text = TlaEmitter.EmitFromJsonDir(Path.Combine(root, "spec", "json"), machine);
        text.Should().Contain($"MODULE {TlaEmitter.ModuleNameFor(machine)} ");
        var seen = 0;
        foreach (var file in Directory.EnumerateFiles(Path.Combine(root, "spec", "json"), "*.g.json"))
        {
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
            var page = doc.RootElement;
            if (page.GetProperty("machine").GetString() != machine) continue;
            var rows = page.GetProperty("kind").GetString() == "state"
                ? page.GetProperty("transitions").EnumerateArray().ToList()
                : page.GetProperty("subroutines").EnumerateArray().SelectMany(s => s.GetProperty("paths").EnumerateArray()).ToList();
            foreach (var row in rows)
            {
                text.Should().Contain($"[id |-> \"{row.GetProperty("id").GetString()}\"", $"{Path.GetFileName(file)} row {row.GetProperty("id").GetString()}");
                seen++;
            }
        }
        seen.Should().BePositive($"spec/json has rows for machine {machine}");
    }

    [Fact]
    public void The_data_link_module_keeps_its_name()
    {
        TlaEmitter.ModuleNameFor(TlaEmitter.DataLink).Should().Be("Ax25DataLinkTables");
        TlaEmitter.FileNameFor(TlaEmitter.DataLink).Should().Be(TlaEmitter.FileName);
    }

    [Fact]
    public void The_explorer_fixture_tables_render_too()
    {
        var root = FindRepoRoot();
        foreach (var fixture in new[] { "tables-pre38", "tables-pre40" })
        {
            var dir = Path.Combine(root, "codegen", "tests", "Packet.Sdl.Explorer.Tests", "fixtures", fixture);
            TlaEmitter.EmitFromJsonDir(dir).Should().Contain("MODULE Ax25DataLinkTables", fixture);
        }
    }

    private static string FindRepoRoot()
    {
        var assemblyDir = Path.GetDirectoryName(typeof(TlaEmitterTests).Assembly.Location)!;
        var d = new DirectoryInfo(assemblyDir);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "spec-sdl")))
            d = d.Parent;
        if (d is null)
            throw new InvalidOperationException($"can't locate repo root walking up from {assemblyDir}: no spec-sdl/ directory in any ancestor.");
        return d.FullName;
    }
}
