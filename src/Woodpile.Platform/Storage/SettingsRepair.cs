using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization.Metadata;

namespace Woodpile.Platform.Storage;

// A value of a wrong type must not cost the user the rest of the file. The repair removes each such value, so the
// initializer of that property gives its default.
internal static class SettingsRepair
{
    /// <summary>Null when the text is not a JSON object.</summary>
    /// <exception cref="JsonException">The text is not valid JSON.</exception>
    /// <exception cref="ArgumentException">An object has the same name twice.</exception>
    public static Settings? Read(string json)
    {
        if (JsonNode.Parse(json) is not JsonObject root)
        {
            return null;
        }

        var typeInfo = SettingsJsonContext.Default.Settings;
        RemoveBadValues(root, typeInfo);
        return root.Deserialize(typeInfo);
    }

    private static bool Fits(JsonNode? node, JsonTypeInfo typeInfo)
    {
        switch (node)
        {
            case JsonObject value when typeInfo.Kind == JsonTypeInfoKind.Object:
                RemoveBadValues(value, typeInfo);
                return true;
            case JsonObject value when typeInfo.Kind == JsonTypeInfoKind.Dictionary:
                var valueType = TypeInfoOf(typeInfo.ElementType!);
                foreach (var name in value.Where(entry => !Fits(entry.Value, valueType)).Select(entry => entry.Key).ToList())
                {
                    value.Remove(name);
                }

                return true;
            case JsonArray items when typeInfo.Kind == JsonTypeInfoKind.Enumerable:
                var itemType = TypeInfoOf(typeInfo.ElementType!);
                for (var index = items.Count - 1; index >= 0; index--)
                {
                    if (!Fits(items[index], itemType))
                    {
                        items.RemoveAt(index);
                    }
                }

                return true;
            default:
                try
                {
                    JsonSerializer.Deserialize(node?.ToJsonString() ?? "null", typeInfo);
                    return true;
                }
                catch (JsonException)
                {
                    return false;
                }
        }
    }

    private static void RemoveBadValues(JsonObject value, JsonTypeInfo typeInfo)
    {
        foreach (var property in typeInfo.Properties)
        {
            if (!property.IsExtensionData
                && value.TryGetPropertyValue(property.Name, out var node)
                && !Fits(node, TypeInfoOf(property.PropertyType)))
            {
                value.Remove(property.Name);
            }
        }
    }

    private static JsonTypeInfo TypeInfoOf(Type type) =>
        SettingsJsonContext.Default.GetTypeInfo(type)
        ?? throw new InvalidOperationException($"SettingsJsonContext has no {type}.");
}
