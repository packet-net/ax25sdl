using System.Globalization;
using Packet.Sdl.Interpreter;

namespace Packet.Sdl.Explorer;

/// <summary>The explorer's <c>mdl</c> command: one MDL against MDL scenario (docs/explorer.md).</summary>
public static class MdlCli
{
    private const string Usage = """
usage: dotnet run --project codegen/src/Packet.Sdl.Explorer -- mdl [options]

Two Management Data Link machines (figc5) over an XID channel.

  --tables DIR          JSON tables directory (default spec/json)
  --requests-a N        MDL-NEGOTIATE Requests A's layer 3 issues (default 1)
  --requests-b N        the same for B (default 0); both non-zero may collide
  --nm201 N             retry limit NM201 (default 1)
  --budget N            channel fault budget (default 0)
  --faults LIST         comma list of drop,dup (default drop,dup)
  --current v22|v20     values before any exchange (default v22)
  --as-drawn LIST       read these slips as drawn: 126,127,129,130,131,157 (default: all pinned)
  --low-limit A|B|AB    that station states N1, k, N2 and T1 limits below the default
  --absent-default      an absent COP or OF field selects the default (6.3.2), not the current value
  --undrawn-ignore      an undrawn input is ignored, not reported (ax25spec#133)
  --octet-swap          the two ends use different octet orders for the bit-field parameters (ax25spec#213)
  --allow-unordered     seed a station that can do SREJ/REJ but not SREJ even under #157's ordering (reading 8)
  --inject-at A|B       hand that station one frame, as received, once
  --inject FORM         frmr-xid, frmr-other, xid-p0 or xid-response
  --caps-a SPEC         A's capabilities: atom=t|f|tf,... (atoms not listed keep their default)
  --caps-b SPEC         the same for B
  --check LIST          add checks: third-reject-mode
  --disable LIST        drop checks: agreement, termination, xid-lost, no-mdl-error, keep-unasked, lesser-of, deadlock
  --max-states N        visited-state cap (default 2000000)
  --fired               list the table rows fired

exit code: 0 clean, 1 violation, 2 cap hit
""";

    public static int Run(string[] args)
    {
        var o = new MdlOptions();
        var fired = false;
        try
        {
            for (var i = 0; i < args.Length; i++)
            {
                string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value");
                int Int() => int.Parse(Next(), CultureInfo.InvariantCulture);
                switch (args[i])
                {
                    case "--help" or "-h": Console.WriteLine(Usage); return 0;
                    case "--tables": o = o with { TablesDir = Next() }; break;
                    case "--requests-a": o = o with { RequestsA = Int() }; break;
                    case "--requests-b": o = o with { RequestsB = Int() }; break;
                    case "--nm201": o = o with { Nm201 = Int() }; break;
                    case "--budget": o = o with { Budget = Int() }; break;
                    case "--faults":
                        o = o with { Faults = Next().Split(',').Aggregate(MdlFaults.None, (f, n) => f | n switch { "drop" => MdlFaults.Drop, "dup" => MdlFaults.Duplicate, _ => throw new ArgumentException($"unknown fault `{n}`") }) };
                        break;
                    case "--current":
                    {
                        var c = Next();
                        o = o with { Current = c is "v20" or "v22" ? c : throw new ArgumentException("--current v22|v20") };
                        break;
                    }
                    case "--as-drawn":
                        foreach (var n in Next().Split(','))
                            o = o with
                            {
                                Readings = n switch
                                {
                                    "126" => o.Readings with { OneCounter = false },
                                    "127" => o.Readings with { RetransmitStays = false },
                                    "129" => o.Readings with { ResponseEchoesP = false },
                                    "130" => o.Readings with { ReceiveDefaultIsTransmit = false },
                                    "131" => o.Readings with { BindEvident = false },
                                    "157" => o.Readings with { RejectOrdered = false },
                                    _ => throw new ArgumentException($"--as-drawn: 126, 127, 129, 130, 131 or 157, not `{n}`"),
                                },
                            };
                        break;
                    case "--absent-default": o = o with { Readings = o.Readings with { AbsentDefaults = true } }; break;
                    case "--low-limit": o = o with { LowLimitAt = Next() }; break;
                    case "--undrawn-ignore": o = o with { UndrawnIgnore = true }; break;
                    case "--octet-swap": o = o with { OctetSwap = true }; break;
                    case "--allow-unordered": o = o with { AllowUnordered = true }; break;
                    case "--inject-at":
                    {
                        var a = Next();
                        o = o with { InjectAt = a is "A" or "B" ? a : throw new ArgumentException("--inject-at A|B") };
                        break;
                    }
                    case "--inject":
                        o = o with
                        {
                            Inject = Next() switch
                            {
                                "frmr-xid" => MdlInject.FrmrXid,
                                "frmr-other" => MdlInject.FrmrOther,
                                "xid-p0" => MdlInject.XidP0,
                                "xid-response" => MdlInject.XidResponse,
                                var f => throw new ArgumentException($"unknown --inject form `{f}`"),
                            },
                        };
                        break;
                    case "--caps-a": o = o with { CapsA = MdlOptions.ParseCaps(Next()) }; break;
                    case "--caps-b": o = o with { CapsB = MdlOptions.ParseCaps(Next()) }; break;
                    case "--check":
                        foreach (var n in Next().Split(','))
                            o = o with { Checks = o.Checks | (n == "third-reject-mode" ? MdlChecks.ThirdRejectMode : throw new ArgumentException($"unknown check `{n}`")) };
                        break;
                    case "--disable":
                        foreach (var n in Next().Split(','))
                            o = o with
                            {
                                Checks = o.Checks & ~(n switch
                                {
                                    "agreement" => MdlChecks.Agreement,
                                    "termination" => MdlChecks.Termination,
                                    "xid-lost" => MdlChecks.XidLost,
                                    "no-mdl-error" => MdlChecks.NoMdlError,
                                    "keep-unasked" => MdlChecks.KeepUnasked,
                                    "lesser-of" => MdlChecks.LesserOf,
                                    "deadlock" => MdlChecks.Deadlock,
                                    _ => throw new ArgumentException($"unknown check `{n}`"),
                                }),
                            };
                        break;
                    case "--max-states": o = o with { MaxStates = Int() }; break;
                    case "--fired": fired = true; break;
                    default: throw new ArgumentException($"unknown option `{args[i]}`\n{Usage}");
                }
            }
            if ((o.InjectAt.Length > 0) != (o.Inject != MdlInject.None)) throw new ArgumentException("--inject-at and --inject go together");
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException)
        {
            Console.Error.WriteLine(ex.Message);
            return 64;
        }

        Console.WriteLine("scenario: " + o);
        MdlResult r;
        try { r = MdlExplorer.Run(o); }
        catch (ArgumentException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 64;
        }
        Console.WriteLine(r.Render());
        if (fired) foreach (var f in r.Fired.Order(StringComparer.Ordinal)) Console.WriteLine("fired " + f);
        return r.Kind switch { "clean" => 0, "bound" => 2, _ => 1 };
    }
}
