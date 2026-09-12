namespace EnigmaMod.UI
{
    /// <summary>
    /// Fixed child paths inside the bundled EnigmaPanel prefab. Single source of
    /// truth for the installer/handlers (mirrors RadioNavigation's PrefabNames).
    /// </summary>
    internal static class PrefabNames
    {
        public const string Root = "EnigmaPanel";

        // Machine + text panels
        public const string EncodeText = "Scroll View Encode/Viewport/TextEncode";
        public const string DecodeText = "Scroll View Decode/Viewport/TextDecode";

        // Key book overlay
        public const string BookPanel = "book-panel";
        public const string BookBackground = "book-panel/Background";
        public const string BookHeader = "book-panel/Header";
        public const string BookText = "book-panel/Scroll View/Viewport/BookText";
        public const string BookFooter = "book-panel/Footer";
    }
}
