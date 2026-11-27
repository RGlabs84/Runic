namespace Wub_Runic.Core
{
    /// <summary>
    /// Display labels for the 4 spell keys and the spellbook key, so the HUD and spellbook show what is actually
    /// bound (BarrkUI QuickBar.cs:100 reads its bound key the same way) without depending on the Casting/UI
    /// features' config types. Casting writes the slot labels whenever its key config changes; UI writes the book
    /// label. Defaults match DESIGN.md §2.
    /// </summary>
    public static class RunicKeys
    {
        public static readonly string[] SlotLabels = { "Alt+1", "Alt+2", "Alt+3", "Alt+4" };
        public static string BookLabel = "Alt+B";

        public static string Slot(int index) =>
            index >= 0 && index < SlotLabels.Length ? SlotLabels[index] : "";
    }
}
