using Packet.Sdl.Interpreter;

namespace Packet.Sdl.Interpreter.Tests;

/// <summary>The Management Data Link interpreter (packet-net/ax25sdl#158 PR 2) on the shared table machine: one exchange, step by step, and the readings of docs/mdl-lm-policies.md.</summary>
public class MdlMachineTests
{
    private static readonly Lazy<TableSet> Tables = new(() =>
    {
        var d = new DirectoryInfo(Path.GetDirectoryName(typeof(MdlMachineTests).Assembly.Location)!);
        while (d is not null && !Directory.Exists(Path.Combine(d.FullName, "spec-sdl"))) d = d.Parent!;
        return TableLoader.Load(Path.Combine(d!.FullName, "spec", "json"), "management_data_link");
    });

    private static ManagementDataLinkMachine New(string own, MdlReadings? readings = null) =>
        new(Tables.Value, MdlValues.Own(own, low: false), ManagementDataLinkMachine.CapabilityAtoms.ToDictionary(a => a, ManagementDataLinkMachine.DefaultCapability),
            MdlViews.Version22, nm201: 1, readings ?? MdlReadings.Pinned);

    [Fact]
    public void One_exchange_negotiates_and_both_views_agree()
    {
        var a = New("A");
        var b = New("B");
        var request = a.Dispatch(new MdlInput("MDL_NEGOTIATE_request"));
        request.TransitionId.Should().Be("t01_mdl_negotiate_request");
        a.State.Should().Be("Negotiating");
        a.Tm201.Should().Be(TimerStatus.Running);
        var command = request.Effects.OfType<XidFrameEffect>().Single().Frame;
        command.Command.Should().BeTrue();
        command.Pf.Should().BeTrue();
        command.Fields.N1.Should().Be(MdlValues.OwnA);

        var answer = b.Dispatch(MdlInput.FromFrame(command));
        answer.TransitionId.Should().Be("t02_xid_command_received_yes");
        answer.Paths.Should().Contain("N1_Notification_Response:t01_n1_notification_response_yes_yes");
        var response = answer.Effects.OfType<XidFrameEffect>().Single().Frame;
        response.Pf.Should().BeTrue("ax25spec#129 pinned: the response answers the command's poll");

        var done = a.Dispatch(MdlInput.FromFrame(response));
        done.TransitionId.Should().Be("t04_xid_response_received_yes");
        done.Effects.OfType<UpperEffect>().Select(u => u.Primitive).Should().Equal("MDL_NEGOTIATE_confirm");
        a.State.Should().Be("Ready");
        a.Views.TxN1.Should().Be(MdlValues.OwnB, "A sends within the N1 B stated");
        b.Views.TxN1.Should().Be(MdlValues.OwnA);
        a.Views.Modulo.Should().Be(b.Views.Modulo);
    }

    [Fact]
    public void A_refusal_falls_back_to_the_default_and_130_as_drawn_does_not()
    {
        foreach (var pinned in new[] { true, false })
        {
            var caps = ManagementDataLinkMachine.CapabilityAtoms.ToDictionary(x => x, ManagementDataLinkMachine.DefaultCapability);
            caps["transmit_N1_acceptable"] = false;
            var a = new ManagementDataLinkMachine(Tables.Value, MdlValues.OwnA, caps, MdlViews.Version22, 1, MdlReadings.Pinned with { ReceiveDefaultIsTransmit = pinned });
            var b = New("B");
            var command = a.Dispatch(new MdlInput("MDL_NEGOTIATE_request")).Effects.OfType<XidFrameEffect>().Single().Frame;
            var response = b.Dispatch(MdlInput.FromFrame(command)).Effects.OfType<XidFrameEffect>().Single().Frame;
            a.Dispatch(MdlInput.FromFrame(response)).Refused.Should().Equal("N1");
            a.Views.TxN1.Should().Be(pinned ? MdlValues.Default : MdlValues.Current);
        }
    }

    [Fact]
    public void The_reject_mode_is_offered_as_one_ordered_selection()
    {
        // ax25sdl#165: A can do both modes and offers only its highest; B can do selective reject only.
        foreach (var ordered in new[] { true, false })
        {
            var caps = ManagementDataLinkMachine.CapabilityAtoms.ToDictionary(x => x, ManagementDataLinkMachine.DefaultCapability);
            caps["SREJ_or_REJ_acceptable"] = true;
            var readings = MdlReadings.Pinned with { RejectOrdered = ordered };
            var a = new ManagementDataLinkMachine(Tables.Value, MdlValues.OwnA, caps, MdlViews.Version22, 1, readings);
            var b = New("B", readings);
            var command = a.Dispatch(new MdlInput("MDL_NEGOTIATE_request")).Effects.OfType<XidFrameEffect>().Single().Frame;
            command.Fields.Of.Should().Be(new OfField(true, true, true, false), "4.3.3.7 encodes one reject mode");
            var response = b.Dispatch(MdlInput.FromFrame(command)).Effects.OfType<XidFrameEffect>().Single().Frame;
            a.Dispatch(MdlInput.FromFrame(response));
            var expected = ordered ? "srej" : "implicit";
            b.Views.Reject.Should().Be(expected, ordered ? "the 1998 ordering: an offer of selective reject-reject admits selective reject" : "as drawn, B reads the selective reject bit alone");
            a.Views.Reject.Should().Be(expected);
        }
    }

    [Fact]
    public void As_drawn_the_first_call_binds_to_nothing()
    {
        var a = New("A", MdlReadings.Pinned with { BindEvident = false });
        var act = () => a.Dispatch(new MdlInput("MDL_NEGOTIATE_request"));
        act.Should().Throw<InvalidOperationException>().WithMessage("*Initiate Classes of Procedures Negotiation*does not bind*");
    }

    [Fact]
    public void A_command_in_Negotiating_is_held_and_released_in_Ready()
    {
        var a = New("A");
        a.Dispatch(new MdlInput("MDL_NEGOTIATE_request"));
        var held = a.Dispatch(new MdlInput("XID_command_received", true, XidFields.None));
        held.TransitionId.Should().Be(TableMachine<MdlInput>.SaveTransitionId);
        a.HeldInputs.Should().HaveCount(1);
        a.TakeReleasable().Should().BeNull("Negotiating still saves it");
        a.Dispatch(new MdlInput("TM201_expiry"));
        a.Dispatch(new MdlInput("TM201_expiry")).Effects.OfType<UpperEffect>().Single().Primitive.Should().Be("MDL_ERROR_indicate_C");
        a.TakeReleasable()!.Event.Should().Be("XID_command_received");
    }
}
