using System.Text.Json;
using CatgirlStudio.Core;

namespace CatgirlStudio.Engine;

internal sealed class StudioGraphTransport(NativeCatalog catalog) : IStudioGraphTransport
{
    public JsonElement Execute(string operation, JsonElement input, JsonElement? request = null)
    {
        using var result = catalog.ExecuteStudio(operation, input, request);
        return result.RootElement.Clone();
    }
}
