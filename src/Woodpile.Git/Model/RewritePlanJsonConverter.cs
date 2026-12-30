using System.Text.Json;
using System.Text.Json.Serialization;

namespace Woodpile.Git.Model;

internal sealed class RewritePlanJsonConverter : JsonConverter<RewritePlan>
{
    public override RewritePlan Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            throw new JsonException($"Expected a JSON object for the rewrite plan, found {reader.TokenType}.");
        }

        string? sha = null;
        RewriteAction? action = null;
        while (reader.Read())
        {
            if (reader.TokenType == JsonTokenType.EndObject)
            {
                break;
            }

            if (reader.TokenType != JsonTokenType.PropertyName)
            {
                throw new JsonException($"Expected a property name in the rewrite plan, found {reader.TokenType}.");
            }

            var name = reader.GetString();
            if (!reader.Read())
            {
                throw new JsonException("The rewrite plan ends before its value.");
            }

            switch (name)
            {
                case "sha":
                    sha = ReadString(ref reader, name);
                    break;
                case "action":
                    action = ReadAction(ref reader);
                    break;
                default:
                    reader.Skip();
                    break;
            }
        }

        if (sha is null)
        {
            throw new JsonException("The rewrite plan has no sha.");
        }

        if (action is not { } knownAction)
        {
            throw new JsonException("The rewrite plan has no action.");
        }

        return new RewritePlan(sha, knownAction);
    }

    public override void Write(Utf8JsonWriter writer, RewritePlan value, JsonSerializerOptions options)
    {
        if (RewriteActionText.ToGitWord(value.Action) is not { } word)
        {
            throw new JsonException($"Unknown rewrite action value {(int)value.Action}.");
        }

        writer.WriteStartObject();
        writer.WriteString("sha", value.Sha);
        writer.WriteString("action", word);
        writer.WriteEndObject();
    }

    private static string ReadString(ref Utf8JsonReader reader, string name)
    {
        if (reader.TokenType == JsonTokenType.String && reader.GetString() is { } value)
        {
            return value;
        }

        throw new JsonException($"Expected a string for the rewrite plan {name}, found {reader.TokenType}.");
    }

    private static RewriteAction ReadAction(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.String && reader.GetString() is { } text)
        {
            if (RewriteActionText.TryParse(text, out var action))
            {
                return action;
            }

            throw new JsonException($"Unknown rewrite action \"{text}\". Expected \"reword\", \"fixup\" or \"drop\".");
        }

        throw new JsonException($"Expected a string for the rewrite action, found {reader.TokenType}.");
    }
}
