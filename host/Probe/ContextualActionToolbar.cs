// Only the isolated host replay loads this probe. Never staged beside the mod.
namespace PortUI
{
    internal static class ContextualActionToolbar
    {
        public static bool Active { get; set; }
        internal static bool released;
        internal static int ends, cancels;
        internal static bool deselected;

        public static void End()
        {
            ends++;
            if (Active) released = true;
        }

        public static void Cancel(bool deselect)
        {
            cancels++;
            deselected |= deselect;
            Active = released = false;
        }
    }
}
