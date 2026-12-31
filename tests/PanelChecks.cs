using Xunit;

/// <summary>
/// One fact per subject. Every subject keeps its checks in a <c>*Checks</c> class; a fact fails on the first
/// broken check of its subject and the other subjects still run. Filter with
/// <c>dotnet test --filter DisplayName~Supervision</c>.
/// </summary>
public sealed class PanelChecks
{
    private static void Check(bool condition, string message) => Assert.True(condition, message);

    [Fact] public void PanelOptions() => PanelOptionsChecks.Run(Check);
    [Fact] public void SessionIdentity() => SessionIdentityChecks.Run(Check);
    [Fact] public void BoardTilePipeline() => BoardTilePipelineChecks.Run(Check);
    [Fact] public void SupportRequest() => SupportRequestChecks.Run(Check);
    [Fact] public void BoardUrlWriter() => BoardUrlWriterChecks.Run(Check);
    [Fact] public void PanelLocation() => PanelLocationChecks.Run(Check);
    [Fact] public void HistoryChart() => HistoryChartChecks.Run(Check);
    [Fact] public Task InfrastructureMonitor() => InfrastructureMonitorChecks.Run(Check);
    [Fact] public Task ControllerQueueDistribution() => ControllerQueueDistributionChecks.Run(Check);
    [Fact] public Task ExtensionNamesReader() => ExtensionNamesReaderChecks.Run(Check);
    [Fact] public Task QueueDistributionSession() => QueueDistributionSessionChecks.Run(Check);
    [Fact] public void CardIdentity() => CardIdentityChecks.Run(Check);
    [Fact] public Task ChannelActions() => ChannelActionsChecks.Run(Check);
    [Fact] public Task LiveObservationSession() => LiveObservationSessionChecks.Run(Check);
    [Fact] public void PhoneNumberPresentation() => PhoneNumberPresentationChecks.Run(Check);
    [Fact] public void InboundCatalogue() => InboundCatalogueChecks.Run(Check);
    [Fact] public void InboundCall() => InboundCallChecks.Run(Check);
    [Fact] public void PanelText() => PanelTextChecks.Run(Check);
    [Fact] public void PanelDiagnostic() => PanelDiagnosticChecks.Run(Check);
    [Fact] public void SupportChat() => SupportChatChecks.Run(Check);
    [Fact] public void CardMatcher() => CardMatcherChecks.Run(Check);
    [Fact] public void BoardTotals() => BoardTotalsChecks.Run(Check);
    [Fact] public void QueueCardGrouping() => QueueCardGroupingChecks.Run(Check);
    [Fact] public void QueueCardOrder() => QueueCardOrderChecks.Run(Check);
    [Fact] public void TrunkGroupingHangup() => TrunkGroupingHangupChecks.Run(Check);
    [Fact] public void QueueResourceIdentity() => QueueResourceIdentityChecks.Run(Check);
    [Fact] public Task QueueIdentityLookup() => QueueIdentityLookupChecks.Run(Check);
    [Fact] public void SharedPrefix() => SharedPrefixChecks.Run(Check);
    [Fact] public void QueueDistribution() => QueueDistributionChecks.Run(Check);
    [Fact] public void AutoSignIn() => AutoSignInChecks.Run(Check);
    [Fact] public Task Migration() => MigrationChecks.Run(Check);
    [Fact] public Task SessionStore() => SessionStoreChecks.Run(Check);
    [Fact] public void Registration() => RegistrationChecks.Run(Check);
    [Fact] public void EndpointRegistration() => EndpointRegistrationChecks.Run(Check);
    [Fact] public Task ContextCard() => ContextCardChecks.Run(Check);
    [Fact] public Task EndpointContact() => EndpointContactChecks.Run(Check);
    [Fact] public Task QueueExtensions() => QueueExtensionChecks.Run(Check);
    [Fact] public Task SharedExtension() => SharedExtensionChecks.Run(Check);
    [Fact] public void QueueFreshness() => QueueFreshnessChecks.Run(Check);
    [Fact] public void QueueDiagnostic() => QueueDiagnosticChecks.Run(Check);
    [Fact] public void AnnouncementHistory() => AnnouncementHistoryChecks.Run(Check);
    [Fact] public Task Accounting() => AccountingChecks.Run(Check);
    [Fact] public Task CustomerAccess() => CustomerAccessChecks.Run(Check);
    [Fact] public Task RepresentativePortfolio() => RepresentativePortfolioChecks.Run(Check);
    [Fact] public Task DisplayPairing() => DisplayPairingChecks.Run(Check);
    [Fact] public Task Impersonation() => ImpersonationChecks.Run(Check);
    [Fact] public Task ProductShowcase() => ProductShowcaseChecks.Run(Check);
    [Fact] public Task Session() => SessionChecks.Run(Check);
    [Fact] public Task SessionIsolation() => SessionIsolationChecks.Run(Check);
    [Fact] public void PbxNodeMetrics() => PbxNodeMetricsChecks.Run(Check);
    [Fact] public Task Operations() => OperationsChecks.Run(Check);
    [Fact] public void BoardSupervision() => BoardSupervisionChecks.Run(Check);
    [Fact] public Task SharedTelemetry() => SharedTelemetryChecks.Run(Check);
    [Fact] public Task SharedTelemetryLifetime() => SharedTelemetryLifetimeChecks.Run(Check);
    [Fact] public void CallGrouping() => CallGroupingChecks.Run(Check);
    [Fact] public void QueueCallFlow() => QueueCallFlowChecks.Run(Check);
    [Fact] public Task QueueBoard() => QueueBoardChecks.Run(Check);
    [Fact] public Task RepresentativeQueue() => RepresentativeQueueChecks.Run(Check);
    [Fact] public Task GlobalQueue() => GlobalQueueChecks.Run(Check);
    [Fact] public void OperatorBoard() => OperatorBoardChecks.Run(Check);
    [Fact] public void DialFailure() => DialFailureChecks.Run(Check);
    [Fact] public void CallRefusal() => CallRefusalChecks.Run(Check);
    [Fact] public Task BoardConfiguration() => BoardConfigurationChecks.Run(Check);
    [Fact] public void FopRules() => FopRulesChecks.Run(Check);
    [Fact] public Task BoardInventory() => BoardInventoryChecks.Run(Check);
    [Fact] public void BoardViewQuery() => BoardViewQueryChecks.Run(Check);
}
