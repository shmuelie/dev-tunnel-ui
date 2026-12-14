using DevTunnelUi.Core.Diagnostics;
using DevTunnelUi.Core.Management;
using DevTunnelUi.Core.Models;
using DevTunnelUi.Tests.Fakes;
using DevTunnelUi.ViewModels.Dialogs;
using Microsoft.DevTunnels.Contracts;
using Xunit;

namespace DevTunnelUi.Tests;

public sealed class DialogViewModelValidationTests
{
    [Fact]
    public async Task CreateTunnelDialogViewModel_ValidatesPortAndChecksNameAvailability()
    {
        FakeTunnelManagementClient fakeMgmt = new() { NextNameAvailable = true };
        DevTunnelManagementService mgmt = new(new FakeManagementClientFactory(fakeMgmt), new TraceSourceRingBuffer());

        CreateTunnelDialogViewModel vm = new(
            mgmt,
            [new ClusterDetails("usw2", "https://usw2.example", "West US 2")],
            recommendedClusterId: "usw2",
            defaultProtocol: TunnelProtocol.Https);

        Assert.False(vm.CheckNameAvailabilityCommand.CanExecute(null));

        vm.TunnelName = "my-api";
        Assert.True(vm.CheckNameAvailabilityCommand.CanExecute(null));
        await vm.CheckNameAvailabilityCommand.ExecuteAsync(null);
        Assert.Equal("Available", vm.NameAvailabilityText);

        vm.InitialPortText = "99999";
        Assert.False(vm.ValidateAndReport());
        Assert.Contains("1 and 65535", vm.ValidationMessage);

        vm.InitialPortText = "5000";
        Assert.True(vm.ValidateAndReport());
        CreateTunnelRequest req = vm.BuildRequest();
        Assert.Equal("my-api", req.Name);
        Assert.Single(req.InitialPorts);
        Assert.Equal(5000, req.InitialPorts[0].PortNumber);
        Assert.Equal(TunnelProtocol.Https, req.InitialPorts[0].Protocol);
    }

    [Fact]
    public void UpsertPortDialogViewModel_ValidatesPortRange()
    {
        UpsertPortDialogViewModel vm = new();
        vm.PortNumber = 0;
        Assert.False(vm.ValidateAndReport());
        Assert.NotEmpty(vm.ValidationMessage);

        vm.PortNumber = 8080;
        vm.PortName = "api";
        Assert.True(vm.ValidateAndReport());
        UpsertPortRequest req = vm.BuildRequest();
        Assert.Equal(8080, req.PortNumber);
        Assert.Equal("api", req.Name);
    }

    [Fact]
    public void AddAccessRuleDialogViewModel_RequiresSubjectsForNonAnonymousRules()
    {
        AddAccessRuleDialogViewModel vm = new();
        Assert.False(vm.ShowSubjectFields);
        Assert.True(vm.ValidateAndReport());

        // Switch to Users (index 2)
        vm.SelectedEntryTypeIndex = 2;
        Assert.True(vm.ShowSubjectFields);
        Assert.False(vm.ValidateAndReport());

        vm.SubjectsText = "alice@contoso.com";
        Assert.True(vm.ValidateAndReport());
        AccessRuleInput input = vm.BuildInput();
        Assert.Equal(TunnelAccessControlEntryType.Users, input.EntryType);
        Assert.Equal(["alice@contoso.com"], input.Subjects);
    }

    [Fact]
    public void QuickHostAndConnectDialogViewModels_ValidateRequiredInputs()
    {
        QuickHostDialogViewModel qh = new();
        qh.PortsText = "not-a-port";
        Assert.False(qh.ValidateAndReport());

        qh.PortsText = "3000, 5000, 3000";
        Assert.True(qh.ValidateAndReport());
        Assert.Equal([3000, 5000], qh.BuildResult().Ports);

        ConnectTunnelDialogViewModel conn = new();
        List<string?> changedProps = [];
        conn.ErrorsChanged += (_, e) => changedProps.Add(e.PropertyName);

        Assert.False(conn.ValidateAndReport());
        Assert.True(conn.HasErrors);

        conn.TunnelId = "my-tunnel";
        conn.ClusterId = "usw2";
        Assert.False(conn.HasErrors);
        Assert.Contains(nameof(ConnectTunnelDialogViewModel.TunnelId), changedProps);
        Assert.True(conn.ValidateAndReport());
        Assert.Equal("my-tunnel", conn.BuildResult().TunnelId);

        changedProps.Clear();
        conn.TunnelId = string.Empty;
        Assert.True(conn.HasErrors);
        Assert.Contains(nameof(ConnectTunnelDialogViewModel.TunnelId), changedProps);
    }
}
