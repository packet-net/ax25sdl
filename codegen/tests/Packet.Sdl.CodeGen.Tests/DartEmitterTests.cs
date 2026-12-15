using System.Diagnostics;

namespace Packet.Sdl.CodeGen.Tests;

/// <summary>
/// Black-box tests of the Dart emitter. Each test sets up a fixture YAML,
/// runs the codegen with <c>--dart --dart-out X --dart-tests Y</c> as a
/// subprocess, and asserts on the generated <c>.g.dart</c> shape, the
/// typed closed-set enums, the package entry library, the generated
/// per-page test, idempotency, and dart format cleanliness when the Dart
/// SDK is on PATH.
/// </summary>
public class DartEmitterTests
{
    private const string MinimalEvents = """
        primitives_upper:
          - DL_DISCONNECT_request
          - DL_CONNECT_request
        frames_received:
          - I_received
        catchalls: []
        internal: []
        timers:
          - T1_expiry
        """;

    private const string ValidMinimalPage = """
        machine: data_link
        state: Connected
        coverage: partial
        source:
          spec: test_spec
          figure: figc.test
        save:
          - DL_CONNECT_request
        decisions: []
        transitions:
          - id: t01_dl_disconnect_request
            on: DL_DISCONNECT_request
            path:
              - { action: send_disc, kind: signal_lower }
            next: AwaitingRelease
        """;

    [Fact]
    public void Dart_only_emits_dart_files_and_skips_other_backends()
    {
        using var r = new CodegenRunner();
        r.WriteEventsCatalog(MinimalEvents);
        r.WritePage("data-link/connected.sdl.yaml", ValidMinimalPage);

        var result = r.RunDart();

        result.ExitCode.Should().Be(0, $"stderr: {result.Stderr}\nstdout: {result.Stdout}");

        r.DartExists("connected.g.dart").Should().BeTrue();
        r.DartExists("ax25_action_verb.g.dart").Should().BeTrue();
        r.DartExists("ax25_guard.g.dart").Should().BeTrue();
        r.DartExists("ax25_event.g.dart").Should().BeTrue();
        r.DartTestExists("connected_g_test.dart").Should().BeTrue();
        File.Exists(r.DartLibraryPath).Should().BeTrue();

        // Only Dart is selected, so the C# and Rust sandbox dirs stay empty.
        Directory.EnumerateFiles(r.OutDir, "*.g.cs").Should().BeEmpty();
        Directory.EnumerateFiles(r.TestsDir, "*.g.Tests.cs").Should().BeEmpty();
        Directory.EnumerateFiles(r.RustOutDir, "*.g.rs").Should().BeEmpty();
    }

    [Fact]
    public void Generated_dart_page_is_const_and_uses_typed_closed_sets()
    {
        using var r = new CodegenRunner();
        r.WriteEventsCatalog(MinimalEvents);
        r.WritePage("data-link/connected.sdl.yaml", ValidMinimalPage);

        var result = r.RunDart();

        result.ExitCode.Should().Be(0, $"stderr: {result.Stderr}");
        var gen = r.ReadDart("connected.g.dart");

        gen.Should().Contain("import 'types.dart';");
        gen.Should().Contain("const StatePage dataLinkConnected = StatePage(");
        gen.Should().Contain("on: Ax25Event.dlDisconnectRequest");
        gen.Should().Contain("verb: Ax25ActionVerb.sendDisc");
        gen.Should().Contain("kind: ActionKind.signalLower");
        gen.Should().Contain("saves: [Ax25Event.dlConnectRequest],");
        // The typed fields never carry raw spec strings.
        gen.Should().NotContain("on: 'DL_DISCONNECT_request'");
        gen.Should().NotContain("verb: 'send_disc'");
    }

    [Fact]
    public void Generated_dart_library_exports_types_and_pages()
    {
        using var r = new CodegenRunner();
        r.WriteEventsCatalog(MinimalEvents);
        r.WritePage("data-link/connected.sdl.yaml", ValidMinimalPage);

        var result = r.RunDart();

        result.ExitCode.Should().Be(0, $"stderr: {result.Stderr}");
        var library = r.ReadDartLibrary();
        library.Should().Contain("export 'src/types.dart';");
        library.Should().Contain("export 'src/connected.g.dart';");
    }

    [Fact]
    public void Generated_dart_closed_sets_are_enums_with_canonical_text_and_ids()
    {
        using var r = new CodegenRunner();
        r.WriteEventsCatalog(MinimalEvents);
        r.WritePage("data-link/connected.sdl.yaml", ValidMinimalPage);

        var result = r.RunDart();

        result.ExitCode.Should().Be(0, $"stderr: {result.Stderr}");

        var verb = r.ReadDart("ax25_action_verb.g.dart");
        verb.Should().Contain("enum Ax25ActionVerb {");
        verb.Should().MatchRegex(@"sendDisc\('send_disc', \d+\),");
        verb.Should().Contain("final String canonical;");
        verb.Should().Contain("final int id;");

        var evt = r.ReadDart("ax25_event.g.dart");
        evt.Should().Contain("enum Ax25Event {");
        evt.Should().MatchRegex(@"dlDisconnectRequest\('DL_DISCONNECT_request', \d+\),");
    }

    [Fact]
    public void Guard_is_emitted_as_sealed_guard_terms_not_raw_string()
    {
        using var r = new CodegenRunner();
        r.WriteEventsCatalog(MinimalEvents);
        r.WritePredicatesCatalog("""
            flags:
              - name: peer_receiver_busy
                aliases:
                  - peer_busy
            """);
        r.WritePage("data-link/connected.sdl.yaml", """
            machine: data_link
            state: Connected
            coverage: partial
            source: { spec: test, figure: f }
            decisions:
              - id: peer_busy_q
                question: "Peer busy?"
                predicate: peer_busy
            transitions:
              - id: t01_yes
                on: I_received
                path:
                  - { decision: peer_busy_q, branch: "Yes" }
                  - { action: cleanup, kind: processing }
                next: Connected
              - id: t02_no
                on: I_received
                path:
                  - { decision: peer_busy_q, branch: "No" }
                  - { action: cleanup, kind: processing }
                next: Connected
            """);

        var result = r.RunDart();
        result.ExitCode.Should().Be(0, $"stderr: {result.Stderr}");

        var guardEnum = r.ReadDart("ax25_guard.g.dart");
        guardEnum.Should().Contain("enum Ax25Guard {");
        guardEnum.Should().MatchRegex(@"peerReceiverBusy\('peer_receiver_busy', \d+\),");

        var gen = r.ReadDart("connected.g.dart");
        gen.Should().Contain("GuardAtom(Ax25Guard.peerReceiverBusy)");
        gen.Should().Contain("NegatedGuard(Ax25Guard.peerReceiverBusy)");
        // Neither the alias nor the canonical leaks as a raw guard string.
        gen.Should().NotContain("peer_busy");
        gen.Should().NotContain("guard: '");
    }

    [Fact]
    public void Generated_dart_test_file_asserts_transitions_guards_actions_and_saves()
    {
        using var r = new CodegenRunner();
        r.WriteEventsCatalog(MinimalEvents);
        r.WritePage("data-link/connected.sdl.yaml", ValidMinimalPage);

        var result = r.RunDart();
        result.ExitCode.Should().Be(0, $"stderr: {result.Stderr}");

        var test = r.ReadDartTest("connected_g_test.dart");
        test.Should().Contain("import 'package:ax25sdl/ax25sdl.dart';");
        test.Should().Contain("import 'package:test/test.dart';");
        test.Should().Contain("final t = _find(");
        test.Should().Contain("expect(t.on, Ax25Event.dlDisconnectRequest);");
        test.Should().Contain("expect(t.next, 'AwaitingRelease');");
        test.Should().Contain("expect(t.actions[0].verb, Ax25ActionVerb.sendDisc);");
        test.Should().Contain("expect(t.actions[0].kind, ActionKind.signalLower);");
        test.Should().Contain("expect(dataLinkConnected.saves, [Ax25Event.dlConnectRequest]);");
        test.Should().Contain("TransitionSpec _find(List<TransitionSpec> transitions, String id) {");
    }

    [Fact]
    public void Loop_while_emits_typed_guard_predicate_in_loop_range()
    {
        using var r = new CodegenRunner();
        r.WriteEventsCatalog(MinimalEvents);
        r.WritePage("data-link/connected.sdl.yaml", """
            machine: data_link
            state: Connected
            coverage: partial
            source: { spec: test, figure: f }
            decisions:
              - id: has_more
                question: "More?"
                predicate: more_available
            transitions:
              - id: t01_drain
                on: I_received
                path:
                  - { decision: has_more, branch: "Yes" }
                  - loop_while: has_more
                    body:
                      - { action: retrieve_one, kind: processing }
                  - { action: cleanup, kind: processing }
                next: Connected
              - id: t02_no_more
                on: I_received
                path:
                  - { decision: has_more, branch: "No" }
                  - { action: cleanup, kind: processing }
                next: Connected
            """);

        var result = r.RunDart();
        result.ExitCode.Should().Be(0, $"stderr: {result.Stderr}");

        var gen = r.ReadDart("connected.g.dart");
        gen.Should().Contain("LoopRange(");
        gen.Should().Contain("start: 0,");
        gen.Should().Contain("length: 1,");
        gen.Should().Contain("predicate: GuardAtom(Ax25Guard.moreAvailable),");
        gen.Should().Contain("testAtEnd: false,");
    }

    [Fact]
    public void Second_dart_run_is_idempotent()
    {
        using var r = new CodegenRunner();
        r.WriteEventsCatalog(MinimalEvents);
        r.WritePage("data-link/connected.sdl.yaml", ValidMinimalPage);

        var first = r.RunDart();
        first.ExitCode.Should().Be(0, $"first run stderr: {first.Stderr}");

        var firstPage = r.ReadDart("connected.g.dart");
        var firstTest = r.ReadDartTest("connected_g_test.dart");
        var firstVerb = r.ReadDart("ax25_action_verb.g.dart");
        var firstLibrary = r.ReadDartLibrary();

        var second = r.RunDart();
        second.ExitCode.Should().Be(0, $"second run stderr: {second.Stderr}");

        r.ReadDart("connected.g.dart").Should().Be(firstPage);
        r.ReadDartTest("connected_g_test.dart").Should().Be(firstTest);
        r.ReadDart("ax25_action_verb.g.dart").Should().Be(firstVerb);
        r.ReadDartLibrary().Should().Be(firstLibrary);
    }

    [Fact]
    public void Generated_dart_is_clean_under_dart_format_when_dart_is_on_path()
    {
        using var r = new CodegenRunner();
        r.WriteEventsCatalog(MinimalEvents);
        r.WritePage("data-link/connected.sdl.yaml", ValidMinimalPage);
        r.WritePage("data-link/second.sdl.yaml", """
            machine: data_link
            state: Disconnected
            coverage: partial
            source: { spec: test_spec, figure: figc.test2 }
            decisions:
              - id: has_more
                question: "More?"
                predicate: more_available
            transitions:
              - id: t01_drain
                on: I_received
                path:
                  - { decision: has_more, branch: "Yes" }
                  - loop_while: has_more
                    body:
                      - { action: srt_assign_7_srt_8_plus_t1_8_remaining_time_on_t1_when_last_stopped_8, kind: processing }
                next: Disconnected
              - id: t02_no_more
                on: I_received
                path:
                  - { decision: has_more, branch: "No" }
                next: Disconnected
            """);

        var result = r.RunDart();
        result.ExitCode.Should().Be(0, $"stderr: {result.Stderr}");

        var psi = new ProcessStartInfo("dart")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        psi.ArgumentList.Add("format");
        // Match spec/dart/pubspec.yaml's language version (sdk: ^3.0.0);
        // without a package config the formatter otherwise defaults to the
        // newest language version and formats enum terminators differently.
        psi.ArgumentList.Add("--language-version=3.0");
        psi.ArgumentList.Add("--output=none");
        psi.ArgumentList.Add("--set-exit-if-changed");
        psi.ArgumentList.Add(r.DartOutDir);
        psi.ArgumentList.Add(r.DartTestsDir);
        psi.ArgumentList.Add(r.DartLibraryPath);

        Process process;
        try
        {
            process = Process.Start(psi)!;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // The Dart SDK is optional for the codegen test suite (the csharp
            // CI job may not have it); the dart-drift job runs the real check.
            return;
        }
        using (process)
        {
            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();
            process.WaitForExit();
            process.ExitCode.Should().Be(0,
                $"generated Dart must be dart-format clean when dart is on PATH.\nstdout: {stdout}\nstderr: {stderr}");
        }
    }

    [Fact]
    public void Dart_format_warns_once_when_dart_version_is_not_pinned()
    {
        using var r = new CodegenRunner();
        r.WriteEventsCatalog(MinimalEvents);
        r.WritePage("data-link/connected.sdl.yaml", ValidMinimalPage);
        var fakeBin = r.WriteFakeBin("dart", FakeDartScript("9.9.9"));

        var result = r.RunDart(fakeBin);

        result.ExitCode.Should().Be(0, $"stderr: {result.Stderr}");
        var warnings = result.Stderr
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(line => line.Contains("::warning::", StringComparison.Ordinal))
            .ToList();
        warnings.Should().ContainSingle();
        warnings[0].Should().Contain("3.13.7");
        warnings[0].Should().Contain("9.9.9");
    }

    [Fact]
    public void Dart_format_stays_quiet_when_dart_version_is_pinned()
    {
        using var r = new CodegenRunner();
        r.WriteEventsCatalog(MinimalEvents);
        r.WritePage("data-link/connected.sdl.yaml", ValidMinimalPage);
        var fakeBin = r.WriteFakeBin("dart", FakeDartScript("3.13.7"));

        var result = r.RunDart(fakeBin);

        result.ExitCode.Should().Be(0, $"stderr: {result.Stderr}");
        result.Stderr.Should().NotContain("::warning::");
    }

    [Fact]
    public void Dart_format_drains_large_stderr_and_stdout_without_deadlocking()
    {
        using var r = new CodegenRunner();
        r.WriteEventsCatalog(MinimalEvents);
        r.WritePage("data-link/connected.sdl.yaml", ValidMinimalPage);
        var fakeBin = r.WriteFakeBin("dart", FakeDartScript("3.13.7", floodOutput: true));

        var result = r.RunDart(fakeBin);

        result.ExitCode.Should().Be(0, $"stderr: {result.Stderr}");
        result.Stderr.Should().NotContain("::warning::");
    }

    private static string FakeDartScript(string version, bool floodOutput = false)
    {
        var flood = floodOutput
            ? "head -c 262144 /dev/zero | tr '\\000' 'x' >&2\n"
              + "head -c 262144 /dev/zero | tr '\\000' 'x'\n"
            : "";
        return "#!/bin/sh\n"
            + "if [ \"$1\" = \"--version\" ]; then\n"
            + $"  printf 'Dart SDK version: %s (stable) on \"linux_x64\"\\n' '{version}' >&2\n"
            + "  exit 0\n"
            + "fi\n"
            + flood
            + "exit 0\n";
    }
}
