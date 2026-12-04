using System;
using System.Text.RegularExpressions;
using Raylib_cs;
using LJTrainer.Core;

namespace LJTrainer.UI
{
    public static class UpdateModal
    {
        public static bool IsOpen => UpdateManager.ShowUpdatePrompt || UpdateManager.IsDownloading;

        public static void Draw(int screenWidth, int screenHeight, float scale, bool inputActive = true)
        {
            if (!IsOpen) return;

            float uiS = MathF.Min(Math.Clamp(scale, 0.85f, 1.3f), 1.2f);

            Raylib.DrawRectangle(0, 0, screenWidth, screenHeight, new Color((byte)0, (byte)0, (byte)0, (byte)165));

            int popW = Math.Min((int)(640 * uiS), screenWidth - 40);
            int popH = Math.Min((int)(390 * uiS), screenHeight - 40);
            int popX = (screenWidth - popW) / 2;
            int popY = (screenHeight - popH) / 2;

            Theme.DrawBackdropBlur(popX, popY, popW, popH, 4);
            Theme.DrawVguiOutset(popX, popY, popW, popH, Theme.BgDark);

            int headH = (int)(32 * uiS);
            Raylib.DrawRectangle(popX + 1, popY + 1, popW - 2, headH, Theme.BgPanelHeader);
            Raylib.DrawLine(popX + 1, popY + headH, popX + popW - 2, popY + headH, Theme.BevelDark);

            string title = Loc.T("kzprotool — Update Available", "kzprotool — Доступно обновление");
            Theme.DrawText(title, popX + 12, popY + (headH - Theme.GetScaledFontSize(11)) / 2, 11, Theme.NeonCyan);

            var rel = UpdateManager.LatestRelease;
            string newVer = rel?.TagName ?? Loc.T("new version", "новая версия");

            int curY = popY + headH + 12;
            string verText = Loc.T($"Current: {UpdateManager.CurrentVersion}  ->  New: {newVer}", $"Текущая: {UpdateManager.CurrentVersion}  ->  Новая: {newVer}");
            Theme.DrawText(verText, popX + 14, curY, 11, Theme.NeonGold);
            curY += Theme.GetScaledFontSize(11) + 10;

            string rawBody = rel?.Body ?? "";
            string cleanBody = CleanMarkdown(rawBody);
            if (string.IsNullOrWhiteSpace(cleanBody))
            {
                cleanBody = Loc.T(
                    "- Updated interface and optimizations\n- Improved overlay performance and telemetry",
                    "- Обновленный интерфейс и оптимизация\n- Улучшенная работа оверлея и телеметрии");
            }

            Theme.DrawText(Loc.T("Changelog:", "Список изменений:"), popX + 14, curY, 10, Theme.TextMuted);
            curY += Theme.GetScaledFontSize(10) + 6;

            int btnH = (int)(30 * uiS);
            int btnY = popY + popH - btnH - 12;
            int noticeH = Theme.GetScaledFontSize(10) + 10;

            int logBoxW = popW - 28;
            int logBoxH = Math.Max(60, btnY - curY - noticeH - 10);
            Theme.DrawVguiInset(popX + 14, curY, logBoxW, logBoxH, Theme.BgDeepWell);

            Theme.BeginClip(popX + 18, curY + 4, logBoxW - 8, logBoxH - 8);
            string[] lines = cleanBody.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            int lineY = curY + 8;
            for (int i = 0; i < lines.Length && lineY < curY + logBoxH - 6; i++)
            {
                string line = lines[i].Trim();
                if (string.IsNullOrEmpty(line)) continue;
                if (!line.StartsWith("-") && !line.StartsWith("*")) line = "- " + line;
                lineY += Theme.DrawWrappedText(line, popX + 22, lineY, logBoxW - 18, 10, 3, Theme.TextWhite);
            }
            Theme.EndClip();

            int noticeY = curY + logBoxH + 8;
            string notice = Loc.T("All records, settings, and profile data are preserved automatically.", "Все рекорды, настройки и профиль сохраняются автоматически.");
            Theme.DrawText(Theme.TruncateText(notice, popW - 28, 9), popX + 14, noticeY, 9, Theme.NeonGreen);

            if (UpdateManager.IsDownloading)
            {
                int pbX = popX + 14;
                int pbW = popW - 28;
                Theme.DrawVguiInset(pbX, btnY, pbW, btnH, Theme.BgDeepWell);
                float prog = Math.Clamp(UpdateManager.DownloadProgress, 0f, 1f);
                int fillW = (int)((pbW - 4) * prog);
                if (fillW > 2)
                    Raylib.DrawRectangle(pbX + 2, btnY + 2, fillW, btnH - 4, Theme.NeonCyan);
                string progText = Loc.T($"Downloading... {prog * 100:F0}%", $"Загрузка... {prog * 100:F0}%");
                int progW = Theme.MeasureText(progText, 10);
                Theme.DrawText(progText, pbX + (pbW - progW) / 2, btnY + (btnH - Theme.GetScaledFontSize(10)) / 2, 10, Theme.TextWhite);
            }
            else
            {
                int gap = 10;
                int btnW = (popW - 28 - gap) / 2;

                if (Theme.DrawButton(popX + 14, btnY, btnW, btnH, Loc.T("Update Now", "Обновить сейчас"), true, 10, enabled: inputActive))
                    _ = UpdateManager.PerformInAppUpdateAsync();

                if (Theme.DrawButton(popX + 14 + btnW + gap, btnY, btnW, btnH, Loc.T("Later", "Позже"), false, 10, enabled: inputActive))
                    UpdateManager.ShowUpdatePrompt = false;
            }
        }

        private static string CleanMarkdown(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            string res = text
                .Replace("###", "")
                .Replace("##", "")
                .Replace("#", "")
                .Replace("**", "")
                .Replace("`", "");
            res = Regex.Replace(res, @"[\uD800-\uDBFF][\uDC00-\uDFFF]|[\u2600-\u27BF\uFE0F]", "");
            return res.Trim();
        }
    }
}
