using System.Text.Json;
using System.Text.Json.Serialization;

namespace Mantarraya.Auth.Api.Models.Turnno;

public sealed class EmployeePhoneJsonConverter : JsonConverter<string?>
{
    public const string InvalidTypeMarker = "SPEC005_PHONE_JSON_TYPE";
    public override string? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String ? reader.GetString() :
        reader.TokenType == JsonTokenType.Null ? null : throw new JsonException(InvalidTypeMarker);

    public override void Write(Utf8JsonWriter writer, string? value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value);
}
