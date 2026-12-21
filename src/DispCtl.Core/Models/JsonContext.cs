using System.Text.Json.Serialization;

namespace DispCtl.Core.Models;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
    AllowTrailingCommas = true)]
[JsonSerializable(typeof(ProfileConfig))]
[JsonSerializable(typeof(DisplayProfile))]
[JsonSerializable(typeof(List<DisplayInfo>))]
[JsonSerializable(typeof(DiagnosticReport))]
public sealed partial class DispCtlJsonContext : JsonSerializerContext
{
}
