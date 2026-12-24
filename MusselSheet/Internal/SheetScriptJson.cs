namespace MusselSheet.Internal;

using System.Text.Json;

// Already JSON, as interop's reflection loses record parameter names in a trimmed WebAssembly app
internal static class SheetScriptJson
{
    public static JsonElement Null { get; } = ParseNull();

    public static JsonElement ToElement(SheetMap value) => JsonSerializer.SerializeToElement(value, SheetScriptJsonContext.Default.SheetMap);

    public static JsonElement ToElement(ScriptLanguage value) => JsonSerializer.SerializeToElement(value, SheetScriptJsonContext.Default.ScriptLanguage);

    public static JsonElement ToElement(ScriptOptionsData value) => JsonSerializer.SerializeToElement(value, SheetScriptJsonContext.Default.ScriptOptionsData);

    public static JsonElement ToElement(CommitResult value) => JsonSerializer.SerializeToElement(value, SheetScriptJsonContext.Default.CommitResult);

    public static JsonElement ToElement(CustomEditorResult value) => JsonSerializer.SerializeToElement(value, SheetScriptJsonContext.Default.CustomEditorResult);

    public static JsonElement ToElement(PasteResult value) => JsonSerializer.SerializeToElement(value, SheetScriptJsonContext.Default.PasteResult);

    public static JsonElement ToElement(ClipboardText value) => JsonSerializer.SerializeToElement(value, SheetScriptJsonContext.Default.ClipboardText);

    public static JsonElement ToElement(List<ScriptShift> value) => JsonSerializer.SerializeToElement(value, SheetScriptJsonContext.Default.ListScriptShift);

    public static JsonElement ToElement(List<ScriptDayMark?> value) => JsonSerializer.SerializeToElement(value, SheetScriptJsonContext.Default.ListScriptDayMark);

    public static JsonElement ToElement(ScriptMeasure value) => JsonSerializer.SerializeToElement(value, SheetScriptJsonContext.Default.ScriptMeasure);

    private static JsonElement ParseNull()
    {
        using var document = JsonDocument.Parse("null");
        return document.RootElement.Clone();
    }
}
