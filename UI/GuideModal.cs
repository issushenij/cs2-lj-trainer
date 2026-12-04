using System;
using System.Numerics;
using Raylib_cs;
using LJTrainer.Core;

namespace LJTrainer.UI
{
    public class GuideModal
    {
        public bool IsOpen { get; set; } = false;
        private int _activeTab = 0; // 0 = How to Train, 1 = KZ Glossary, 2 = One-Key Technique
        private float _scrollY = 0f;

        public void Draw(int screenWidth, int screenHeight)
        {
            if (!IsOpen)
            {
                _scrollY = 0f;
                return;
            }

            var cfg = AppConfig.Instance;
            float scale = Math.Clamp(cfg.UiScale, 0.85f, 1.25f);
            Vector2 mouse = Raylib.GetMousePosition();

            Theme.GetChromeMetrics(out _, out _, out int topChromeH, out int bottomBarH);
            int pad = 12;
            int areaX = pad;
            int areaY = topChromeH + 10;
            int areaW = Math.Max(400, screenWidth - pad * 2);
            int areaH = Math.Max(320, screenHeight - topChromeH - bottomBarH - 20);

            int subTabH = (int)(26 * scale);
            int sheetY = areaY + subTabH - 1;
            int sheetH = Math.Max(200, areaH - subTabH + 1);

            // VGUI2 sheet (single clean top line in OLED Mono — no double outer frame)
            if (Theme.IsFlatOled)
            {
                Raylib.DrawLine(areaX, sheetY, areaX + areaW, sheetY, Theme.Border);
            }
            else
            {
                Theme.DrawVguiOutset(areaX, sheetY, areaW, sheetH, Theme.BgDark);
                SvgIconManager.DrawKreedzWatermark(areaX + 1, sheetY + 1, areaW - 2, sheetH - 2);
            }

            string[] tabs =
            {
                Loc.T("1. How to Train", "1. Как тренироваться"),
                Loc.T("2. KZ Glossary", "2. Словарь терминов"),
                Loc.T("3. One-Key Technique", "3. Техника One-Key")
            };

            int tx = areaX + 6;
            for (int i = 0; i < tabs.Length; i++)
            {
                int tw = Math.Max((int)(140 * scale), Theme.MeasureText(tabs[i], 10) + 24);
                if (Theme.DrawVguiTab(tx, areaY, tw, subTabH, tabs[i], _activeTab == i, 10))
                {
                    _activeTab = i;
                    _scrollY = 0f;
                }
                tx += tw + 2;
            }

            // Bottom action strip inside Guide sheet
            int footH = 38;
            int footY = sheetY + sheetH - footH;
            Raylib.DrawLine(areaX + 8, footY, areaX + areaW - 8, footY, Theme.IsFlatOled ? Theme.Border : Theme.BevelDark);
            if (!Theme.IsFlatOled)
                Raylib.DrawLine(areaX + 8, footY + 1, areaX + areaW - 8, footY + 1, Theme.BevelLight);

            string goLbl = Loc.T("Back to Trainer [Esc]", "Вернуться в тренажер [Esc]");
            int goW = Math.Max(160, Theme.MeasureText(goLbl, 10) + 24);
            int chkW = Math.Max(260, areaW - goW - 44);
            if (Theme.DrawVguiCheckbox(areaX + 14, footY + 8, chkW, 22,
                Loc.T("Do not show guide on startup", "Не показывать справку при запуске"),
                !cfg.ShowWelcomeGuideOnStartup, true, 10))
            {
                cfg.ShowWelcomeGuideOnStartup = !cfg.ShowWelcomeGuideOnStartup;
                AppConfig.Save();
            }

            if (Theme.DrawButton(areaX + areaW - goW - 12, footY + 6, goW, 26, goLbl, false, 10))
            {
                IsOpen = false;
                return;
            }

            // Scrollable interior
            int vpX = areaX + 10;
            int vpY = sheetY + 10;
            int vpW = areaW - 20;
            int vpH = Math.Max(80, footY - vpY - 8);

            if (mouse.X >= vpX && mouse.X <= vpX + vpW && mouse.Y >= vpY && mouse.Y <= vpY + vpH)
            {
                float wheel = Raylib.GetMouseWheelMove();
                if (wheel != 0) _scrollY -= wheel * (48 * scale);
            }

            Theme.BeginClip(vpX, vpY, vpW, vpH);
            int contentX = vpX + 2;
            int contentW = vpW - 14;
            int totalH = _activeTab switch
            {
                0 => DrawHowToTrainTab(contentX, vpY + 4 - (int)_scrollY, contentW, vpH, scale),
                1 => DrawGlossaryTab(contentX, vpY + 4 - (int)_scrollY, contentW, vpH, scale),
                _ => DrawOneKeyGuideTab(contentX, vpY + 4 - (int)_scrollY, contentW, vpH, scale)
            };
            Theme.EndClip();

            float maxScroll = Math.Max(0, totalH - vpH + 12);
            _scrollY = Math.Clamp(_scrollY, 0, maxScroll);
        }

        private int DrawHowToTrainTab(int cx, int cy, int cw, int availH, float scale)
        {
            int startY = cy;
            int gap = 10;

            (string Title, string Desc)[] steps =
            {
                (
                    Loc.T("Step 1: Start & Raw Mouse Capture (Space)", "Шаг 1: Запуск и захват мыши (Пробел)"),
                    Loc.T("Press Space on the Trainer or Width tab to lock the cursor into direct Raw Input mode without Windows pointer acceleration. Match your exact CS2 sensitivity in Settings -> Mouse & CS2.",
                          "Нажмите Пробел во вкладке Тренажер или Ширина, чтобы перевести мышь в прямой режим Raw Input без системного ускорения. Импортируйте свою сенсу CS2 в Настройки -> Мышь и CS2.")
                ),
                (
                    Loc.T("Step 2: Smooth Mouse Speed & Gain Efficiency (80-95%)", "Шаг 2: Плавность мыши и Gain Efficiency (80-95%)"),
                    Loc.T("Use the Width & Gain Eff tab in Mouse-Only mode with Ghost Pacer enabled. Move at steady velocity matching the Ghost marker without sharp wrist jerks at the start of each strafe.",
                          "Включите вкладку Ширина в режиме Только мышь с гост-ориентиром. Ведите мышь с ровной скоростью вровень с гостом — без резкого рывка кистью в начале стрейфа и без провалов скорости.")
                ),
                (
                    Loc.T("Step 3: Clean A / D Synchronization", "Шаг 3: Чистая синхронизация A / D"),
                    Loc.T("Hold [A] while turning left and [D] while turning right. Release the previous key the exact instant you press the next one to eliminate Overlap (A+D held together) and Dead Air.",
                          "При движении мыши влево держите [A], при движении вправо — [D]. Отпускайте предыдущую клавишу ровно в момент нажатия следующей, чтобы убрать Overlap и Dead Air.")
                ),
                (
                    Loc.T("Step 4: Live CS2 Overlay & Crosshair Target Square", "Шаг 4: Мини-оверлей в CS2 и квадрат на прицеле"),
                    Loc.T("Add -condebug to your CS2 launch options so kzprotool captures every jump live. Toggle the transparent Mini Overlay with F3 and use the Crosshair Target Square to lock consistent strafe width in-game.",
                          "Добавьте -condebug в параметры запуска CS2, чтобы kzprotool ловил каждый прыжок в реальном времени. Включайте прозрачный мини-оверлей клавишей F3 и тренируйте ширину по квадрату на прицеле.")
                )
            };

            for (int i = 0; i < steps.Length; i++)
            {
                int cardH = MeasureStepCardHeight(cw, steps[i].Desc);
                DrawStepCard(cx, cy, cw, cardH, steps[i].Title, steps[i].Desc);
                cy += cardH + gap;
            }

            return cy - startY;
        }

        private int DrawGlossaryTab(int cx, int cy, int cw, int availH, float scale)
        {
            int startY = cy;
            int gap = 10;
            int colW = (cw - 12) / 2;
            int col2W = cw - colW - 12;
            int c2x = cx + colW + 12;

            (string Title, string Desc)[] left =
            {
                (
                    Loc.T("Sync (Synchronization)", "Sync (Синхронизация)"),
                    Loc.T("Share of air ticks where mouse turning matches the active A/D strafe key. Target: > 85%.",
                          "Доля тиков в воздухе, когда направление мыши совпадает с зажатой клавишей A или D. Ориентир: > 85%.")
                ),
                (
                    Loc.T("Bad Angles", "Bad Angles (Плохие углы)"),
                    Loc.T("Share of ticks where turn speed exceeds optimal air-acceleration limits (jerks or overly wide turns). Target: < 3%.",
                          "Доля тиков с рывками мыши или слишком резким поворотом, срывающим ускорение в воздухе. Ориентир: < 3%.")
                ),
                (
                    Loc.T("Overlap (A + D)", "Overlap (Перекрытие A+D)"),
                    Loc.T("Time spent holding A and D simultaneously. Immediately cancels acceleration in CS2. Target: 0%.",
                          "Время одновременного зажатия A и D. Мгновенно обнуляет ускорение в CS2. Идеал: 0%.")
                ),
                (
                    Loc.T("Dead Air", "Dead Air (Пустой поворот)"),
                    Loc.T("Gap between releasing one key and pressing the next while turning in mid-air. Causes lost gain.",
                          "Пауза между отпусканием одной клавиши и нажатием другой во время поворота мыши.")
                )
            };

            (string Title, string Desc)[] right =
            {
                (
                    Loc.T("Gain Efficiency (EFF)", "Gain Efficiency (EFF)"),
                    Loc.T("How close your turn velocity stays to the ideal Source 2 air-accel angle across the entire strafe. Target: 80-92%.",
                          "Насколько точно скорость поворота мыши держится возле идеального угла ускорения Source 2. Ориентир: 80-92%.")
                ),
                (
                    Loc.T("Airpath (AP)", "Airpath (AP)"),
                    Loc.T("Ratio of total curved path length to straight distance. Lower means cleaner, tighter arcs. Target: 1.015 - 1.028.",
                          "Отношение длины дуги полета к прямой дистанции. Чем ближе к 1.000, тем меньше лишних виляний. Ориентир: 1.015 - 1.028.")
                ),
                (
                    Loc.T("Strafe Width (WID)", "Strafe Width (Ширина)"),
                    Loc.T("Total horizontal degrees turned during one strafe. Optimal LJ arcs decay from ~50° on S1 to ~25-35° on mid strafes.",
                          "Угол поворота мыши за один стрейф в градусах. В сильном LJ ширина плавно сужается с ~50° на 1-м до ~25-35° в середине.")
                ),
                (
                    Loc.T("Pre-Speed (PRE)", "Pre-Speed (Разгон)"),
                    Loc.T("Ground speed at the exact takeoff tick via smooth pre-strafe. Max in CKZ: 276 u/s, Vanilla: 250 u/s.",
                          "Скорость на земле в момент отрыва за счет престрейфа. Максимум в CKZ: 276 u/s, Vanilla: 250 u/s.")
                )
            };

            for (int i = 0; i < left.Length; i++)
            {
                int rowH = Math.Max(MeasureStepCardHeight(colW, left[i].Desc), MeasureStepCardHeight(col2W, right[i].Desc));
                DrawStepCard(cx, cy, colW, rowH, left[i].Title, left[i].Desc);
                DrawStepCard(c2x, cy, col2W, rowH, right[i].Title, right[i].Desc);
                cy += rowH + gap;
            }

            return cy - startY;
        }

        private int DrawOneKeyGuideTab(int cx, int cy, int cw, int availH, float scale)
        {
            int startY = cy;
            int gap = 10;

            (string Title, string Desc)[] steps =
            {
                (
                    Loc.T("1. One-Key Concept (Anchor + Tap)", "1. Суть техники One-Key (База + Тап)"),
                    Loc.T("Hold one anchor key ([A] or [D]) continuously for the whole jump, and rhythmically tap & release the opposite key on every mouse reversal. Switch between Classic and 1-Key SOCD on the Trainer tab.",
                          "Зажмите одну базовую клавишу ([A] или [D]) на весь прыжок, а вторую ритмично нажимайте и отпускайте на разворотах мыши. Переключатель режима находится прямо на вкладке Тренажер.")
                ),
                (
                    Loc.T("2. Built-in Virtual SOCD (Last-Input Priority)", "2. Встроенный Virtual SOCD (Приоритет последнего ввода)"),
                    Loc.T("kzprotool simulates last-input priority internally: pressing the tap key overrides the held anchor, and releasing it instantly resumes the anchor — letting you practice on any keyboard.",
                          "kzprotool эмулирует приоритет последнего нажатия: при тапе базовая клавиша мгновенно уступает, а при отжатии сразу возвращается — тренироваться можно на любой клавиатуре.")
                ),
                (
                    Loc.T("3. Press Sync vs Release Sync", "3. Press Sync против Release Sync"),
                    Loc.T("Unlike Classic 2-Key, half of your switches happen on key RELEASE. kzprotool measures Press Sync and Release Sync separately so you can spot late finger lift immediately.",
                          "В One-Key половина переключений происходит в момент ОТЖАТИЯ клавиши. kzprotool измеряет Press Sync и Release Sync раздельно, чтобы сразу видеть задержку отпускания.")
                ),
                (
                    Loc.T("4. 50/50 Phase Balance", "4. Баланс фаз 50/50"),
                    Loc.T("Watch the live Phase Balance bar under the telemetry strip. Keeping Anchor and Tap durations close to 50/50 ensures a straight flight path with minimal lateral drift.",
                          "Следите за шкалой баланса под строкой телеметрии. Равное время базы и тапа (50/50) удерживает ровный полет без увода траектории в сторону.")
                )
            };

            for (int i = 0; i < steps.Length; i++)
            {
                int cardH = MeasureStepCardHeight(cw, steps[i].Desc);
                DrawStepCard(cx, cy, cw, cardH, steps[i].Title, steps[i].Desc);
                cy += cardH + gap;
            }

            return cy - startY;
        }

        private static int MeasureStepCardHeight(int w, string desc)
        {
            int textH = Theme.MeasureWrappedTextHeight(desc, Math.Max(80, w - 24), 10, 4);
            return Math.Max(66, textH + 30);
        }

        private static void DrawStepCard(int x, int y, int w, int h, string title, string desc)
        {
            Theme.DrawVguiGroupBox(x, y, w, h, title);
            Theme.BeginClip(x + 8, y + 18, w - 16, Math.Max(10, h - 22));
            Theme.DrawWrappedText(desc, x + 12, y + 20, w - 24, 10, 4, Theme.TextWhite);
            Theme.EndClip();
        }
    }
}
