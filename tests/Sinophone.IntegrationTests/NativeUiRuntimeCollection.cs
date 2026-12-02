namespace Sinophone.IntegrationTests;

/// <summary>Tests that change the process-wide page-serving state must not run together.</summary>
[CollectionDefinition("NativeUiRuntime", DisableParallelization = true)]
public class NativeUiRuntimeCollection;
