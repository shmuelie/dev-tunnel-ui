using DevTunnelUi.Core.Abstractions;
using DevTunnelUi.Core.Models;
using DevTunnelUi.Core.Ssh;
using DevTunnelUi.Tui.Views;
using DevTunnelUi.ViewModels.Abstractions;
using DevTunnelUi.ViewModels.Dialogs;
using Microsoft.DevTunnels.Contracts;
using Terminal.Gui.App;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace DevTunnelUi.Tui.Services;

internal sealed class TuiDialogService(
    TuiAppContext appContext,
    IDevTunnelManagementService managementService,
    IDtsshService dtsshService) : IDialogService
{
    public Task<CreateTunnelRequest?> ShowCreateTunnelAsync(
        IReadOnlyList<ClusterDetails> clusters,
        string? recommendedClusterId,
        string defaultProtocol) =>
        RunModalAsync<CreateTunnelRequest?>(app =>
        {
            CreateTunnelDialogViewModel vm = new(managementService, clusters, recommendedClusterId, defaultProtocol);
            Dialog dialog = new()
            {
                Title = "Create Dev Tunnel",
                Width = Dim.Percent(80),
                Height = Dim.Percent(85),
            };

            Label nameLabel = new() { Text = "Name (optional):", X = 1, Y = 1 };
            TextField nameField = new() { X = 20, Y = 1, Width = Dim.Fill(22), Text = vm.TunnelName };
            Button checkBtn = new() { Text = "Check", X = Pos.AnchorEnd(10), Y = 1 };
            Label availabilityLabel = new() { X = 20, Y = 2, Width = Dim.Fill(2), Text = string.Empty };

            Label descLabel = new() { Text = "Description:", X = 1, Y = 3 };
            TextField descField = new() { X = 20, Y = 3, Width = Dim.Fill(2), Text = vm.Description };

            Label labelsLabel = new() { Text = "Labels (csv):", X = 1, Y = 5 };
            TextField labelsField = new() { X = 20, Y = 5, Width = Dim.Fill(2), Text = vm.LabelsText };

            Label clusterLabel = new() { Text = "Cluster:", X = 1, Y = 7 };
            ListView clusterList = new()
            {
                X = 20,
                Y = 7,
                Width = Dim.Fill(2),
                Height = Math.Clamp(vm.ClusterChoices.Count, 2, 4),
            };
            clusterList.SetSource(new System.Collections.ObjectModel.ObservableCollection<string>(
                vm.ClusterChoices.Select(c => c.DisplayName)));
            clusterList.SelectedItem = 0;

            Label portLabel = new() { Text = "Initial port:", X = 1, Y = Pos.Bottom(clusterList) + 1 };
            TextField portField = new() { X = 20, Y = Pos.Top(portLabel), Width = 14, Text = vm.InitialPortText };
            Label expLabel = new() { Text = "Expires (hrs):", X = 36, Y = Pos.Top(portLabel) };
            TextField expField = new() { X = 51, Y = Pos.Top(portLabel), Width = 12, Text = string.Empty };

            Label protoLabel = new() { Text = "Protocol:", X = 1, Y = Pos.Bottom(portLabel) + 1 };
            OptionSelector protoSelector = new()
            {
                X = 20,
                Y = Pos.Top(protoLabel),
                Orientation = Orientation.Horizontal,
                Labels = [.. vm.ProtocolChoices],
                Value = vm.SelectedProtocolIndex,
            };

            CheckBox anonCheck = new()
            {
                Text = "Allow anonymous connect",
                X = 20,
                Y = Pos.Bottom(protoSelector) + 1,
                Value = CheckState.UnChecked,
            };
            CheckBox inspectCheck = new()
            {
                Text = "Enable HTTP traffic inspection",
                X = 20,
                Y = Pos.Bottom(anonCheck),
                Value = CheckState.UnChecked,
            };

            Label validationLabel = new()
            {
                X = 1,
                Y = Pos.Bottom(inspectCheck) + 1,
                Width = Dim.Fill(2),
                Text = string.Empty,
            };

            nameField.TextChanged += (_, _) => vm.TunnelName = nameField.Text ?? string.Empty;
            descField.TextChanged += (_, _) => vm.Description = descField.Text ?? string.Empty;
            labelsField.TextChanged += (_, _) => vm.LabelsText = labelsField.Text ?? string.Empty;
            portField.TextChanged += (_, _) => vm.InitialPortText = portField.Text ?? string.Empty;

            checkBtn.Accepting += (_, e) =>
            {
                e.Handled = true;
                if (!vm.CanCheckName)
                {
                    availabilityLabel.Text = "Enter a tunnel name first.";
                    return;
                }

                availabilityLabel.Text = "Checking...";
                _ = Task.Run(async () =>
                {
                    await vm.CheckNameAvailabilityCommand.ExecuteAsync(null);
                    appContext.Invoke(() => availabilityLabel.Text = vm.NameAvailabilityText);
                });
            };

            CreateTunnelRequest? result = null;
            Button okButton = new() { Text = "Create", IsDefault = true };
            Button cancelButton = new() { Text = "Cancel" };

            okButton.Accepting += (_, e) =>
            {
                e.Handled = true;
                vm.TunnelName = nameField.Text ?? string.Empty;
                vm.Description = descField.Text ?? string.Empty;
                vm.LabelsText = labelsField.Text ?? string.Empty;
                vm.InitialPortText = portField.Text ?? string.Empty;
                vm.SelectedClusterIndex = clusterList.SelectedItem ?? 0;
                vm.SelectedProtocolIndex = protoSelector.Value ?? 0;
                vm.AllowAnonymous = anonCheck.Value == CheckState.Checked;
                vm.EnableInspection = inspectCheck.Value == CheckState.Checked;
                vm.ExpirationHours = double.TryParse(expField.Text?.Trim(), out double hrs) ? hrs : double.NaN;

                if (!vm.ValidateAndReport())
                {
                    validationLabel.Text = $"! {vm.ValidationMessage}";
                    return;
                }

                result = vm.BuildRequest();
                app.RequestStop(dialog);
            };
            cancelButton.Accepting += (_, e) =>
            {
                e.Handled = true;
                app.RequestStop(dialog);
            };

            dialog.Add(
                nameLabel, nameField, checkBtn, availabilityLabel,
                descLabel, descField,
                labelsLabel, labelsField,
                clusterLabel, clusterList,
                portLabel, portField, expLabel, expField,
                protoLabel, protoSelector,
                anonCheck, inspectCheck,
                validationLabel);
            dialog.AddButton(okButton);
            dialog.AddButton(cancelButton);

            app.Run(dialog);
            dialog.Dispose();
            return result;
        });

    public Task<UpsertPortRequest?> ShowUpsertPortAsync(TunnelPort? existing, string defaultProtocol) =>
        RunModalAsync<UpsertPortRequest?>(app =>
        {
            UpsertPortDialogViewModel vm = new(existing, defaultProtocol);
            Dialog dialog = new()
            {
                Title = vm.Title,
                Width = Dim.Percent(72),
                Height = 19,
            };

            Label portLabel = new() { Text = "Port (1-65535):", X = 1, Y = 1 };
            TextField portField = new()
            {
                X = 20,
                Y = 1,
                Width = 14,
                Text = ((int)vm.PortNumber).ToString(),
                ReadOnly = !vm.IsPortEditable,
            };

            Label protoLabel = new() { Text = "Protocol:", X = 1, Y = 3 };
            OptionSelector protoSelector = new()
            {
                X = 20,
                Y = 3,
                Orientation = Orientation.Horizontal,
                Labels = [.. vm.ProtocolChoices],
                Value = vm.SelectedProtocolIndex,
            };

            Label nameLabel = new() { Text = "Name:", X = 1, Y = 5 };
            TextField nameField = new() { X = 20, Y = 5, Width = Dim.Fill(2), Text = vm.PortName };

            Label descLabel = new() { Text = "Description:", X = 1, Y = 7 };
            TextField descField = new() { X = 20, Y = 7, Width = Dim.Fill(2), Text = vm.Description };

            Label hostHeaderLabel = new() { Text = "Host header:", X = 1, Y = 9 };
            TextField hostHeaderField = new() { X = 20, Y = 9, Width = Dim.Fill(2), Text = vm.HostHeader };

            Label originHeaderLabel = new() { Text = "Origin header:", X = 1, Y = 11 };
            TextField originHeaderField = new() { X = 20, Y = 11, Width = Dim.Fill(2), Text = vm.OriginHeader };

            CheckBox inspectCheck = new()
            {
                Text = "Enable HTTP traffic inspection",
                X = 20,
                Y = 13,
                Value = vm.EnableInspection ? CheckState.Checked : CheckState.UnChecked,
            };

            Label validationLabel = new() { X = 1, Y = 14, Width = Dim.Fill(2), Text = string.Empty };

            UpsertPortRequest? result = null;
            Button okButton = new() { Text = "Save", IsDefault = true };
            Button cancelButton = new() { Text = "Cancel" };

            okButton.Accepting += (_, e) =>
            {
                e.Handled = true;
                vm.PortNumber = ushort.TryParse(portField.Text?.Trim(), out ushort p) ? p : double.NaN;
                vm.SelectedProtocolIndex = protoSelector.Value ?? 0;
                vm.PortName = nameField.Text ?? string.Empty;
                vm.Description = descField.Text ?? string.Empty;
                vm.HostHeader = hostHeaderField.Text ?? string.Empty;
                vm.OriginHeader = originHeaderField.Text ?? string.Empty;
                vm.EnableInspection = inspectCheck.Value == CheckState.Checked;

                if (!vm.ValidateAndReport())
                {
                    validationLabel.Text = $"! {vm.ValidationMessage}";
                    return;
                }

                result = vm.BuildRequest();
                app.RequestStop(dialog);
            };
            cancelButton.Accepting += (_, e) =>
            {
                e.Handled = true;
                app.RequestStop(dialog);
            };

            dialog.Add(
                portLabel, portField,
                protoLabel, protoSelector,
                nameLabel, nameField,
                descLabel, descField,
                hostHeaderLabel, hostHeaderField,
                originHeaderLabel, originHeaderField,
                inspectCheck, validationLabel);
            dialog.AddButton(okButton);
            dialog.AddButton(cancelButton);

            app.Run(dialog);
            dialog.Dispose();
            return result;
        });

    public Task<AccessRuleInput?> ShowAddAccessRuleAsync() =>
        RunModalAsync<AccessRuleInput?>(app =>
        {
            AddAccessRuleDialogViewModel vm = new();
            Dialog dialog = new()
            {
                Title = "Add Access Control Rule",
                Width = Dim.Percent(75),
                Height = 19,
            };

            Label typeLabel = new() { Text = "Entry Type:", X = 1, Y = 1 };
            OptionSelector typeSelector = new()
            {
                X = 18,
                Y = 1,
                Orientation = Orientation.Horizontal,
                Labels = vm.EntryTypes.Select(t => t.ToString()).ToArray(),
                Value = 0,
            };

            Label subjectsLabel = new() { Text = "Subjects (csv):", X = 1, Y = 3 };
            TextField subjectsField = new() { X = 18, Y = 3, Width = Dim.Fill(2), Text = string.Empty };

            Label orgLabel = new() { Text = "Organization:", X = 1, Y = 5 };
            TextField orgField = new() { X = 18, Y = 5, Width = Dim.Fill(2), Text = string.Empty };

            Label scopesLabel = new() { Text = "Scopes:", X = 1, Y = 7 };
            CheckBox connectCheck = new() { Text = "connect", X = 18, Y = 7, Value = CheckState.Checked };
            CheckBox hostCheck = new() { Text = "host", X = 30, Y = 7, Value = CheckState.UnChecked };
            CheckBox manageCheck = new() { Text = "manage", X = 40, Y = 7, Value = CheckState.UnChecked };
            CheckBox inspectCheck = new() { Text = "inspect", X = 52, Y = 7, Value = CheckState.UnChecked };

            CheckBox denyCheck = new() { Text = "Deny rule (blocks matching subjects)", X = 18, Y = 9, Value = CheckState.UnChecked };
            Label validationLabel = new() { X = 1, Y = 11, Width = Dim.Fill(2), Text = string.Empty };

            void UpdateSubjectFieldsVisibility()
            {
                bool show = (typeSelector.Value ?? 0) != 0;
                subjectsField.Enabled = show;
                orgField.Enabled = show;
            }

            typeSelector.ValueChanged += (_, _) => UpdateSubjectFieldsVisibility();
            UpdateSubjectFieldsVisibility();

            AccessRuleInput? result = null;
            Button okButton = new() { Text = "Add Rule", IsDefault = true };
            Button cancelButton = new() { Text = "Cancel" };

            okButton.Accepting += (_, e) =>
            {
                e.Handled = true;
                vm.SelectedEntryTypeIndex = typeSelector.Value ?? 0;
                vm.SubjectsText = subjectsField.Text ?? string.Empty;
                vm.Organization = orgField.Text ?? string.Empty;
                vm.AllowConnect = connectCheck.Value == CheckState.Checked;
                vm.AllowHost = hostCheck.Value == CheckState.Checked;
                vm.AllowManage = manageCheck.Value == CheckState.Checked;
                vm.AllowInspect = inspectCheck.Value == CheckState.Checked;
                vm.IsDeny = denyCheck.Value == CheckState.Checked;

                if (!vm.ValidateAndReport())
                {
                    validationLabel.Text = $"! {vm.ValidationMessage}";
                    return;
                }

                result = vm.BuildInput();
                app.RequestStop(dialog);
            };
            cancelButton.Accepting += (_, e) =>
            {
                e.Handled = true;
                app.RequestStop(dialog);
            };

            dialog.Add(
                typeLabel, typeSelector,
                subjectsLabel, subjectsField,
                orgLabel, orgField,
                scopesLabel, connectCheck, hostCheck, manageCheck, inspectCheck,
                denyCheck, validationLabel);
            dialog.AddButton(okButton);
            dialog.AddButton(cancelButton);

            app.Run(dialog);
            dialog.Dispose();
            return result;
        });

    public Task<QuickHostResult?> ShowQuickHostAsync(string defaultProtocol) =>
        RunModalAsync<QuickHostResult?>(app =>
        {
            QuickHostDialogViewModel vm = new(defaultProtocol);
            Dialog dialog = new()
            {
                Title = "Quick Host Local Ports",
                Width = Dim.Percent(70),
                Height = 16,
            };

            Label portsLabel = new() { Text = "Local ports:", X = 1, Y = 1 };
            TextField portsField = new() { X = 18, Y = 1, Width = Dim.Fill(2), Text = vm.PortsText };

            Label protoLabel = new() { Text = "Protocol:", X = 1, Y = 3 };
            OptionSelector protoSelector = new()
            {
                X = 18,
                Y = 3,
                Orientation = Orientation.Horizontal,
                Labels = [.. vm.ProtocolChoices],
                Value = vm.SelectedProtocolIndex,
            };

            Label nameLabel = new() { Text = "Tunnel name:", X = 1, Y = 5 };
            TextField nameField = new() { X = 18, Y = 5, Width = Dim.Fill(2), Text = string.Empty };

            CheckBox anonCheck = new() { Text = "Allow anonymous connect", X = 18, Y = 7, Value = CheckState.UnChecked };
            Label validationLabel = new() { X = 1, Y = 9, Width = Dim.Fill(2), Text = string.Empty };

            QuickHostResult? result = null;
            Button okButton = new() { Text = "Start Hosting", IsDefault = true };
            Button cancelButton = new() { Text = "Cancel" };

            okButton.Accepting += (_, e) =>
            {
                e.Handled = true;
                vm.PortsText = portsField.Text ?? string.Empty;
                vm.SelectedProtocolIndex = protoSelector.Value ?? 0;
                vm.TunnelName = nameField.Text ?? string.Empty;
                vm.AllowAnonymous = anonCheck.Value == CheckState.Checked;

                if (!vm.ValidateAndReport())
                {
                    validationLabel.Text = $"! {vm.ValidationMessage}";
                    return;
                }

                result = vm.BuildResult();
                app.RequestStop(dialog);
            };
            cancelButton.Accepting += (_, e) =>
            {
                e.Handled = true;
                app.RequestStop(dialog);
            };

            dialog.Add(portsLabel, portsField, protoLabel, protoSelector, nameLabel, nameField, anonCheck, validationLabel);
            dialog.AddButton(okButton);
            dialog.AddButton(cancelButton);

            app.Run(dialog);
            dialog.Dispose();
            return result;
        });

    public Task<ConnectTunnelResult?> ShowConnectTunnelAsync(
        string? defaultTunnelId = null,
        string? defaultClusterId = null) =>
        RunModalAsync<ConnectTunnelResult?>(app =>
        {
            ConnectTunnelDialogViewModel vm = new(defaultTunnelId, defaultClusterId);
            Dialog dialog = new()
            {
                Title = "Connect to Dev Tunnel",
                Width = Dim.Percent(70),
                Height = 14,
            };

            Label idLabel = new() { Text = "Tunnel ID/Name:", X = 1, Y = 1 };
            TextField idField = new() { X = 18, Y = 1, Width = Dim.Fill(2), Text = vm.TunnelId };

            Label clusterLabel = new() { Text = "Cluster (opt):", X = 1, Y = 3 };
            TextField clusterField = new() { X = 18, Y = 3, Width = Dim.Fill(2), Text = vm.ClusterId };

            Label tokenLabel = new() { Text = "Token (opt):", X = 1, Y = 5 };
            TextField tokenField = new() { X = 18, Y = 5, Width = Dim.Fill(2), Secret = true, Text = string.Empty };

            Label validationLabel = new() { X = 1, Y = 7, Width = Dim.Fill(2), Text = string.Empty };

            ConnectTunnelResult? result = null;
            Button okButton = new() { Text = "Connect", IsDefault = true };
            Button cancelButton = new() { Text = "Cancel" };

            okButton.Accepting += (_, e) =>
            {
                e.Handled = true;
                vm.TunnelId = idField.Text ?? string.Empty;
                vm.ClusterId = clusterField.Text ?? string.Empty;
                vm.AccessToken = tokenField.Text ?? string.Empty;

                if (!vm.ValidateAndReport())
                {
                    validationLabel.Text = $"! {vm.ValidationMessage}";
                    return;
                }

                result = vm.BuildResult();
                app.RequestStop(dialog);
            };
            cancelButton.Accepting += (_, e) =>
            {
                e.Handled = true;
                app.RequestStop(dialog);
            };

            dialog.Add(idLabel, idField, clusterLabel, clusterField, tokenLabel, tokenField, validationLabel);
            dialog.AddButton(okButton);
            dialog.AddButton(cancelButton);

            app.Run(dialog);
            dialog.Dispose();
            return result;
        });

    public Task<string[]?> ShowMintTokenScopesAsync() =>
        RunModalAsync<string[]?>(app =>
        {
            Dialog dialog = new()
            {
                Title = "Mint Tunnel Access Token",
                Width = 54,
                Height = 13,
            };

            Label prompt = new() { Text = "Select scopes for the minted access token:", X = 1, Y = 1 };
            CheckBox connectCheck = new() { Text = "connect (client connections)", X = 2, Y = 3, Value = CheckState.Checked };
            CheckBox hostCheck = new() { Text = "host (host tunnel ports)", X = 2, Y = 4, Value = CheckState.UnChecked };
            CheckBox manageCheck = new() { Text = "manage (update tunnel/ports)", X = 2, Y = 5, Value = CheckState.UnChecked };
            CheckBox inspectCheck = new() { Text = "inspect (HTTP traffic inspection)", X = 2, Y = 6, Value = CheckState.UnChecked };
            Label validationLabel = new() { X = 1, Y = 8, Width = Dim.Fill(2), Text = string.Empty };

            string[]? result = null;
            Button okButton = new() { Text = "Mint Token", IsDefault = true };
            Button cancelButton = new() { Text = "Cancel" };

            okButton.Accepting += (_, e) =>
            {
                e.Handled = true;
                List<string> scopes = [];
                if (connectCheck.Value == CheckState.Checked) scopes.Add(TunnelAccessScopes.Connect);
                if (hostCheck.Value == CheckState.Checked) scopes.Add(TunnelAccessScopes.Host);
                if (manageCheck.Value == CheckState.Checked) scopes.Add(TunnelAccessScopes.Manage);
                if (inspectCheck.Value == CheckState.Checked) scopes.Add(TunnelAccessScopes.Inspect);

                if (scopes.Count == 0)
                {
                    validationLabel.Text = "! Select at least one scope.";
                    return;
                }

                result = [.. scopes];
                app.RequestStop(dialog);
            };
            cancelButton.Accepting += (_, e) =>
            {
                e.Handled = true;
                app.RequestStop(dialog);
            };

            dialog.Add(prompt, connectCheck, hostCheck, manageCheck, inspectCheck, validationLabel);
            dialog.AddButton(okButton);
            dialog.AddButton(cancelButton);

            app.Run(dialog);
            dialog.Dispose();
            return result;
        });

    public Task<string?> ShowAccessTokenInputAsync() =>
        RunModalAsync<string?>(app =>
        {
            Dialog dialog = new()
            {
                Title = "Sign In with Access Token",
                Width = Dim.Percent(70),
                Height = 11,
            };

            Label prompt = new() { Text = "Paste a Microsoft JWT, GitHub token (gho_/ghp_), or tunnel token:", X = 1, Y = 1 };
            TextField tokenField = new() { X = 1, Y = 3, Width = Dim.Fill(2), Secret = true, Text = string.Empty };
            Label validationLabel = new() { X = 1, Y = 5, Width = Dim.Fill(2), Text = string.Empty };

            string? result = null;
            Button okButton = new() { Text = "Apply Token", IsDefault = true };
            Button cancelButton = new() { Text = "Cancel" };

            okButton.Accepting += (_, e) =>
            {
                e.Handled = true;
                string value = tokenField.Text?.Trim() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(value))
                {
                    validationLabel.Text = "! Access token cannot be empty.";
                    return;
                }

                result = value;
                app.RequestStop(dialog);
            };
            cancelButton.Accepting += (_, e) =>
            {
                e.Handled = true;
                app.RequestStop(dialog);
            };

            dialog.Add(prompt, tokenField, validationLabel);
            dialog.AddButton(okButton);
            dialog.AddButton(cancelButton);

            app.Run(dialog);
            dialog.Dispose();
            return result;
        });

    public Task<SshConfigSaveResult?> ShowSshConfigPreviewAsync(
        string defaultHostAlias,
        string tunnelTarget,
        ushort port,
        string configFilePath,
        string? executablePath = null,
        int? connectTimeoutSeconds = null) =>
        RunModalAsync<SshConfigSaveResult?>(app =>
        {
            SshConfigDialogViewModel vm = new(
                dtsshService,
                defaultHostAlias,
                tunnelTarget,
                port,
                configFilePath,
                executablePath,
                connectTimeoutSeconds);

            Dialog dialog = new()
            {
                Title = "Save ~/.ssh/config Entry",
                Width = Dim.Percent(80),
                Height = 20,
            };

            Label pathLabel = new() { Text = $"File: {vm.ConfigFilePath}", X = 1, Y = 1, Width = Dim.Fill(2) };
            Label aliasLabel = new() { Text = "Host Alias:", X = 1, Y = 3 };
            TextField aliasField = new() { X = 15, Y = 3, Width = Dim.Fill(2), Text = vm.HostAlias };
            Label userLabel = new() { Text = "User (opt):", X = 1, Y = 5 };
            TextField userField = new() { X = 15, Y = 5, Width = Dim.Fill(2), Text = vm.UserName };

            Label previewLabel = new() { Text = "Preview:", X = 1, Y = 7 };
            ReadOnlyLinesView previewView = new()
            {
                X = 1,
                Y = 8,
                Width = Dim.Fill(2),
                Height = 6,
            };
            previewView.SetText(vm.PreviewSnippet);
            Label validationLabel = new() { X = 1, Y = 14, Width = Dim.Fill(2), Text = string.Empty };

            void RefreshPreview()
            {
                vm.HostAlias = aliasField.Text ?? string.Empty;
                vm.UserName = userField.Text ?? string.Empty;
                previewView.SetText(vm.PreviewSnippet);
            }

            aliasField.TextChanged += (_, _) => RefreshPreview();
            userField.TextChanged += (_, _) => RefreshPreview();

            SshConfigSaveResult? result = null;
            Button saveButton = new() { Text = "Save to Config", IsDefault = true };
            Button copyButton = new() { Text = "Copy Snippet" };
            Button cancelButton = new() { Text = "Cancel" };

            saveButton.Accepting += (_, e) =>
            {
                e.Handled = true;
                RefreshPreview();
                if (!vm.ValidateAndReport())
                {
                    validationLabel.Text = $"! {vm.ValidationMessage}";
                    return;
                }

                result = vm.BuildResult(copyOnly: false);
                app.RequestStop(dialog);
            };
            copyButton.Accepting += (_, e) =>
            {
                e.Handled = true;
                RefreshPreview();
                if (!vm.ValidateAndReport())
                {
                    validationLabel.Text = $"! {vm.ValidationMessage}";
                    return;
                }

                result = vm.BuildResult(copyOnly: true);
                app.RequestStop(dialog);
            };
            cancelButton.Accepting += (_, e) =>
            {
                e.Handled = true;
                app.RequestStop(dialog);
            };

            dialog.Add(pathLabel, aliasLabel, aliasField, userLabel, userField, previewLabel, previewView, validationLabel);
            dialog.AddButton(saveButton);
            dialog.AddButton(copyButton);
            dialog.AddButton(cancelButton);

            app.Run(dialog);
            dialog.Dispose();
            return result;
        });

    public Task<bool> ConfirmAsync(string title, string message, string primaryButtonText = "Confirm") =>
        RunModalAsync(app =>
        {
            int? chosen = MessageBox.Query(app, title, message, primaryButtonText, "Cancel");
            return chosen == 0;
        });

    public void ShowHelpDialog()
    {
        IApplication? app = appContext.ActiveApplication;
        if (app is null)
        {
            return;
        }

        const string helpBody =
            """
            Global Shortcuts:
              F1  Tunnels        F4  Account
              F2  Sessions       F5  Refresh active view
              F3  SSH            F6  Quotas & Logs
              F7  Settings       ?   Show this help
              Ctrl+Q             Quit & dispose active sessions

            Navigation:
              Tab / Shift+Tab    Move focus between panes and controls
              Arrow Keys         Navigate lists and selectors
              Enter / Space      Activate buttons, checkboxes, or dialogs
              Esc                Cancel modal dialogs / dismiss banner
            """;

        Dialog dialog = new()
        {
            Title = "DevTunnel UI — Keyboard Shortcuts",
            Width = 68,
            Height = 18,
        };

        ReadOnlyLinesView text = new()
        {
            X = 1,
            Y = 1,
            Width = Dim.Fill(2),
            Height = Dim.Fill(3),
        };
        text.SetText(helpBody);
        Button closeBtn = new() { Text = "Close", IsDefault = true };
        closeBtn.Accepting += (_, e) =>
        {
            e.Handled = true;
            app.RequestStop(dialog);
        };

        dialog.Add(text);
        dialog.AddButton(closeBtn);
        app.Run(dialog);
        dialog.Dispose();
    }

    private Task<T> RunModalAsync<T>(Func<IApplication, T> showDialog)
    {
        TaskCompletionSource<T> tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        appContext.Invoke(() =>
        {
            try
            {
                IApplication? app = appContext.ActiveApplication;
                if (app is null)
                {
                    tcs.TrySetResult(default!);
                    return;
                }

                T value = showDialog(app);
                tcs.TrySetResult(value);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });
        return tcs.Task;
    }
}
