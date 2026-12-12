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
        new(Tables.Value, own, ManagementDataLinkMachine.CapabilityAtoms.ToDictionary(a => a, ManagementDataLinkMachine.DefaultCapability),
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
        command.Fields.N1.Should().Be("A");

        var answer = b.Dispatch(MdlInput.FromFrame(command));
        answer.TransitionId.Should().Be("t02_xid_command_received_yes");
        answer.Paths.Should().Contain("N1_Notification_Response:t01_n1_notification_response_yes_yes");
        var response = answer.Effects.OfType<XidFrameEffect>().Single().Frame;
        response.Pf.Should().BeTrue("ax25spec#129 pinned: the response answers the command's poll");

        var done = a.Dispatch(MdlInput.FromFrame(response));
        done.TransitionId.Should().Be("t04_xid_response_received_yes");
        done.Effects.OfType<UpperEffect>().Select(u => u.Primitive).Should().Equal("MDL_NEGOTIATE_confirm");
        a.State.Should().Be("Ready");
        a.Views.TxN1.Should().Be(b.Views.RxN1);
        a.Views.RxN1.Should().Be(b.Views.TxN1);
        a.Views.Modulo.Should().Be(b.Views.Modulo);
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
