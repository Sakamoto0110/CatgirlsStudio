using System.Text.Json;

namespace CatgirlStudio.Core;

/// <summary>Executes a named Studio operation and returns a detached JSON result.</summary>
public interface IStudioGraphTransport
{
    JsonElement Execute(string operation, JsonElement input, JsonElement? request = null);
}
