using System;

namespace LJTrainer.Core
{
    public enum AppLanguage
    {
        En = 0,
        Ru = 1
    }

    /// <summary>
    /// Centralized bilingual localization helper for kzprotool (Full English default + Full Russian).
    /// Zero allocations on lookup; switches live across every screen without restart.
    /// </summary>
    public static class Loc
    {
        public static bool IsRu => AppConfig.Instance.Language == AppLanguage.Ru;
        public static bool IsEn => !IsRu;

        public static string T(string en, string ru) => IsRu ? ru : en;

        public static void ToggleLanguage()
        {
            AppConfig.Instance.Language = IsRu ? AppLanguage.En : AppLanguage.Ru;
            AppConfig.Save();
            MiniConsoleOverlayWindow.InvalidateRender();
        }
    }
}
