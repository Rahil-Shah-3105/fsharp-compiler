namespace FSharp.VisualStudio.Extension;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualStudio.Extensibility;
using System.Threading;
using System;
using Extension = Microsoft.VisualStudio.Extensibility.Extension;
using Microsoft.Extensions.Logging;

/// <summary>
/// Extension entrypoint for the VisualStudio.Extensibility extension.
/// </summary>
[VisualStudioContribution]
internal class ExtensionEntrypoint : Extension
{
private static readonly Microsoft.Extensions.Logging.ILogger _logger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;

    /// <inheritdoc/>
    public override ExtensionConfiguration ExtensionConfiguration => new()
    {
        Metadata = new(
                id: "FSharp.VisualStudio.Extension.4fd40904-7bdd-40b0-82ab-588cbee624d1",
                version: this.ExtensionAssemblyVersion,
                publisherName: "Publisher name",
                displayName: "FSharp.VisualStudio.Extension",
                description: "Extension description"),
    };

    /// <inheritdoc />
    protected override void InitializeServices(IServiceCollection serviceCollection)
    {
		_logger.LogDebug(">>> Entering InitializeServices(serviceCollection={ServiceCollection})", serviceCollection);
        base.InitializeServices(serviceCollection);

        // You can configure dependency injection here by adding services to the serviceCollection.
		_logger.LogDebug("<<< Exiting InitializeServices(serviceCollection={ServiceCollection})", serviceCollection);
    }
}
