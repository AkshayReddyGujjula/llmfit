using System.Text.Json.Serialization;

namespace LlmFitWindows.Core.Settings;

/// <summary>The app's light or dark look. <see cref="System"/> follows Windows.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ThemeChoice>))]
public enum ThemeChoice
{
    System,
    Light,
    Dark,
}

/// <summary>Everything the app itself remembers. llmfit's own options are never stored here: llmfit keeps its own
/// files, and the app only passes flags. Unknown fields in the file are ignored, so a newer file still loads.</summary>
public sealed record AppSettings
{
    /// <summary>The settings file format. Raised only if a field changes meaning.</summary>
    public int Version { get; init; } = 1;

    public ThemeChoice Theme { get; init; } = ThemeChoice.System;

    public static AppSettings Default { get; } = new();
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true, ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true)]
[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJson : JsonSerializerContext;
