using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Threading;
using Raylib_cs;
using LJTrainer.Core;

namespace LJTrainer.UI
{
    public class SettingsDrawer
    {
        public bool IsOpen { get; set; } = false;
        public bool IsCapturingHotkey { get; private set; } = false;

        private int _activeTab = 0; // 0 = Crosshair & Angle, 1 = Mini Overlay, 2 = Mouse & CS2, 3 = Theme & System
        private float _scrollY = 0f;
        private float _targetScrollY = 0f;
        private float _lastMaxScroll = 0f;

        private string _mouseStatusMessage = "";
        private bool _mouseStatusSuccess = false;
        private string _syncStatusMessage = "";
        private bool _syncStatusSuccess = false;
        private List<CS2ProfileOption>? _cachedProfiles = null;
        private static int _fileDialogOpenFlag = 0;

        // Individual slider drag states
        private bool _dragOverlayScale;
        private bool _dragTrajW;
        private bool _dragTrajH;
        private bool _dragTargetDeg;
        private bool _dragTolerance;
        private bool _dragRevFilter;
        private bool _dragIdleReset;
        private bool _dragArSize;
        private bool _dragArThick;
        private bool _dragArOffsetY;
        private bool _dragArGhostSize;
        private bool _dragIdleOp;
        private bool _dragActiveOp;
        private bool _dragBarW;
        private bool _dragBarH;
        private bool _dragSens;
        private bool _dragStrafeDur;
        private bool _dragVolume;

        public void SetActiveTab(int tab)
        {
            _activeTab = Math.Clamp(tab, 0, 3);
            _scrollY = 0f;
            _targetScrollY = 0f;
            ResetAllDrags();
        }

        private void ResetAllDrags()
        {
            _dragOverlayScale = false;
            _dragTrajW = false;
            _dragTrajH = false;
            _dragTargetDeg = false;
            _dragTolerance = false;
            _dragRevFilter = false;
            _dragIdleReset = false;
            _dragArSize = false;
            _dragArThick = false;
            _dragArOffsetY = false;
            _dragArGhostSize = false;
            _dragIdleOp = false;
            _dragActiveOp = false;
            _dragBarW = false;
            _dragBarH = false;
            _dragSens = false;
            _dragStrafeDur = false;
            _dragVolume = false;
        }

        public void Draw(int screenWidth, int screenHeight)
        {
            if (!IsOpen)
            {
                _cachedProfiles = null;
                ResetAllDrags();
                IsCapturingHotkey = false;
                return;
            }

            // Poll global key capture when binding overlay toggle hotkey
            if (IsCapturingHotkey)
            {
                int cap = GlobalHotkeyHelper.PollKeyCapture(out int capturedVk);
                if (cap == 1)
                {
                    AppConfig.Instance.OverlayToggleHotkeyVk = capturedVk;
                    AppConfig.Save();
                    IsCapturingHotkey = false;
                }
                else if (cap == 2)
                {
                    AppConfig.Instance.OverlayToggleHotkeyVk = 0;
                    AppConfig.Save();
                    IsCapturingHotkey = false;
                }
                else if (cap == -1)
                {
                    IsCapturingHotkey = false;
                }
            }

            if (_cachedProfiles == null)
                _cachedProfiles = CS2ConfigImporter.GetDetectedProfiles();

            var cfg = AppConfig.Instance;
            float scale = Math.Clamp(cfg.UiScale, 0.85f, 1.25f);
            Vector2 mouse = Raylib.GetMousePosition();

            Theme.GetChromeMetrics(out _, out _, out int topChromeH, out int bottomBarH);
            int pad = 12;
            int areaX = pad;
            int areaY = topChromeH + 10;
            int areaW = Math.Max(400, screenWidth - pad * 2);
            int areaH = Math.Max(320, screenHeight - topChromeH - bottomBarH - 20);

            // Overlapping VGUI2 Options Sub-Tabs
            int subTabH = (int)(26 * scale);
            int sheetY = areaY + subTabH - 1;
            int sheetH = Math.Max(200, areaH - subTabH + 1);

            // Draw main Options sheet FIRST so active tab can merge seamlessly into its top edge
            // In OLED Mono, use a single clean horizontal rule (no double outer box inside the window border)
            if (Theme.IsFlatOled)
            {
                Raylib.DrawLine(areaX, sheetY, areaX + areaW, sheetY, Theme.Border);
            }
            else
            {
                Theme.DrawVguiOutset(areaX, sheetY, areaW, sheetH, Theme.BgDark);
                SvgIconManager.DrawKreedzWatermark(areaX + 1, sheetY + 1, areaW - 2, sheetH - 2);
            }

            string[] subTabLabels =
            {
                Loc.T("Crosshair & Angle", "Прицел и угол"),
                Loc.T("Mini Overlay", "Мини-оверлей"),
                Loc.T("Mouse & CS2", "Мышь и CS2"),
                Loc.T("Theme & System", "Тема и система")
            };

            int tx = areaX + 6;
            for (int i = 0; i < subTabLabels.Length; i++)
            {
                int tw = Math.Max((int)(116 * scale), Theme.MeasureText(subTabLabels[i], 10) + 24);
                if (Theme.DrawVguiTab(tx, areaY, tw, subTabH, subTabLabels[i], _activeTab == i, 10))
                {
                    if (_activeTab != i)
                    {
                        _activeTab = i;
                        _scrollY = 0f;
                        _targetScrollY = 0f;
                        ResetAllDrags();
                    }
                }
                tx += tw + 2;
            }

            // Right close button + auto-save note on sub-tab bar
            string closeLbl = Loc.T("Close [Esc]", "Закрыть [Esc]");
            int closeW = Math.Max(92, Theme.MeasureText(closeLbl, 9) + 18);
            int closeX = areaX + areaW - closeW - 4;
            if (Theme.DrawButton(closeX, areaY + 2, closeW, subTabH - 4, closeLbl, false, 9))
            {
                IsOpen = false;
                return;
            }

            string autoNote = Loc.T("Changes save automatically", "Изменения сохраняются сразу");
            int noteW = Theme.MeasureText(autoNote, 9);
            if (tx + noteW + 24 < closeX)
                Theme.DrawText(autoNote, closeX - noteW - 12, areaY + (subTabH - Theme.GetScaledFontSize(9)) / 2, 9, Theme.TextDim);

            // Scrollable interior of Options sheet
            int vpX = areaX + 8;
            int vpY = sheetY + 8;
            int vpW = areaW - 16;
            int vpH = sheetH - 16;

            if (mouse.X >= vpX && mouse.X <= vpX + vpW && mouse.Y >= vpY && mouse.Y <= vpY + vpH)
            {
                float wheel = Raylib.GetMouseWheelMove();
                if (wheel != 0) _targetScrollY -= wheel * (52 * scale);
            }

            _targetScrollY = Math.Clamp(_targetScrollY, 0, Math.Max(0, _lastMaxScroll));
            float smooth = 1f - MathF.Exp(-18f * MathF.Max(Raylib.GetFrameTime(), 0.001f));
            _scrollY += (_targetScrollY - _scrollY) * smooth;
            _scrollY = Math.Clamp(_scrollY, 0, Math.Max(0, _lastMaxScroll));

            Theme.BeginClip(vpX, vpY, vpW, vpH);

            int innerX = vpX + 4;
            int innerW = vpW - 14; // Reserve space for scrollbar
            int startY = vpY + 4 - (int)_scrollY;
            int endY = _activeTab switch
            {
                0 => DrawTabCrosshairAndAngle(innerX, startY, innerW, scale, cfg),
                1 => DrawTabMiniOverlay(innerX, startY, innerW, scale, cfg),
                2 => DrawTabMouseAndCS2(innerX, startY, innerW, scale, cfg),
                _ => DrawTabThemeAndSystem(innerX, startY, innerW, scale, cfg)
            };

            Theme.EndClip();

            int totalH = (endY + (int)_scrollY) - (vpY + 4) + 8;
            float maxScroll = Math.Max(0, totalH - vpH);
            _lastMaxScroll = maxScroll;
            _targetScrollY = Math.Clamp(_targetScrollY, 0, maxScroll);
            if (maxScroll <= 0) _scrollY = 0;

            if (maxScroll > 1f)
            {
                int sbX = vpX + vpW - 8;
                Theme.DrawVguiInset(sbX, vpY, 8, vpH, Theme.BgRecessed);
                float thumbPct = Math.Clamp((float)vpH / Math.Max(1, totalH), 0.14f, 1.0f);
                int thumbH = Math.Max(24, (int)((vpH - 4) * thumbPct));
                int thumbY = vpY + 2 + (int)((vpH - 4 - thumbH) * Math.Clamp(_scrollY / maxScroll, 0f, 1f));
                Theme.DrawVguiOutset(sbX + 1, thumbY, 6, thumbH, Theme.BgDark);
            }
        }

        // =========================================================================
        // CLEAN VGUI2 FORM ROW HELPERS
        // =========================================================================
        private static int DrawLabeledRow(int x, int y, int w, string label, Action<int, int, int, int> drawCtrl, float ctrlRatio = 0.56f, int rowH = 26)
        {
            int ctrlW = Math.Clamp((int)(w * ctrlRatio), 160, Math.Max(160, w - 120));
            int lblW = Math.Max(80, w - ctrlW - 10);
            int lh = Theme.GetScaledFontSize(10);
            Theme.DrawText(Theme.TruncateText(label, lblW, 10), x, y + (rowH - lh) / 2, 10, Theme.TextWhite);
            drawCtrl(x + w - ctrlW, y, ctrlW, rowH);
            return y + rowH + 7;
        }

        private static int DrawSliderRow(int x, int y, int w, string label,
            float val, float min, float max, float step, string valueText,
            ref bool dragging, Action<float> onLiveChange, Action? onCommit = null)
        {
            bool localDrag = dragging;
            float nextVal = val;
            bool released = false;

            int nextY = DrawLabeledRow(x, y, w, label, (cx, cy, cw, ch) =>
            {
                nextVal = Theme.DrawVguiTickSlider(cx, cy, cw, ch, val, min, max, valueText, ref localDrag, out released, step, 58);
            }, 0.58f, 26);

            dragging = localDrag;
            if (MathF.Abs(nextVal - val) > 0.0005f) onLiveChange(nextVal);
            if (released)
            {
                if (onCommit != null) onCommit();
                else AppConfig.Save();
            }
            return nextY;
        }

        // =========================================================================
        // TAB 0: CROSSHAIR & TURN ANGLE (2-COLUMN + LIVE CROSSHAIR APPEARANCE PREVIEW)
        // =========================================================================
        private int DrawTabCrosshairAndAngle(int x, int y, int w, float scale, AppConfig cfg)
        {
            int gap = 14;
            int leftW = (int)((w - gap) * 0.56f);
            int rightW = w - gap - leftW;
            int rightX = x + leftW + gap;

            // --- LEFT COLUMN ---
            int ly = y;

            // Group 1: Turn Angle Indicator Mode & Style
            bool isAr = cfg.OverlayGuideVisualMode == 2;
            int grp1H = !cfg.OverlayGuideEnabled ? 54 : (isAr ? 204 : (cfg.OverlayGuideDetached ? 186 : 148));
            Theme.DrawVguiGroupBox(x, ly, leftW, grp1H, Loc.T("Turn Angle Indicator", "Индикатор угла поворота"));
            {
                int ix = x + 12, iw = leftW - 24, iy = ly + 20;

                if (Theme.DrawVguiCheckbox(ix, iy, iw, 22, Loc.T("Enable in-game turn angle guide", "Включить подсказку угла поворота в CS2"), cfg.OverlayGuideEnabled, true, 10))
                {
                    cfg.OverlayGuideEnabled = !cfg.OverlayGuideEnabled;
                    if (cfg.OverlayGuideEnabled) GlobalRawMouseTracker.ResetLiveState();
                    WindowOverlayManager.RefreshMiniSizeIfActive();
                    AppConfig.Save();
                }
                iy += 28;

                if (cfg.OverlayGuideEnabled)
                {
                    int modeSeg = isAr ? 0 : (cfg.OverlayGuideVisualMode == 1 ? 1 : 2);
                    string[] modeLbls = { Loc.T("Square", "Квадрат"), Loc.T("Glow Bar", "Свечение"), Loc.T("Slider", "Ползунок") };
                    iy = DrawLabeledRow(ix, iy, iw, Loc.T("Indicator type:", "Тип индикатора:"), (cx, cy, cw, ch) =>
                    {
                        int next = Theme.DrawSegmentedControl(cx, cy, cw, ch, modeLbls, modeSeg, 10);
                        if (next != modeSeg)
                        {
                            cfg.OverlayGuideVisualMode = next == 0 ? 2 : (next == 1 ? 1 : 0);
                            GlobalRawMouseTracker.ResetLiveState();
                            WindowOverlayManager.RefreshMiniSizeIfActive();
                            AppConfig.Save();
                        }
                    });

                    if (isAr)
                    {
                        string[] styleLbls = { Loc.T("Frame", "Рамка"), Loc.T("Corners", "Уголки"), Loc.T("Filled", "Залитый") };
                        iy = DrawLabeledRow(ix, iy, iw, Loc.T("Square style:", "Форма квадрата:"), (cx, cy, cw, ch) =>
                        {
                            int next = Theme.DrawSegmentedControl(cx, cy, cw, ch, styleLbls, Math.Clamp(cfg.OverlayArBoxStyle, 0, 2), 10);
                            if (next != cfg.OverlayArBoxStyle) { cfg.OverlayArBoxStyle = next; AppConfig.Save(); }
                        });

                        string[] fovLbls = { "16:9 (106°)", "4:3 (90°)", "16:10 (100°)" };
                        iy = DrawLabeledRow(ix, iy, iw, Loc.T("CS2 aspect / FOV:", "Экран CS2 (FOV):"), (cx, cy, cw, ch) =>
                        {
                            int next = Theme.DrawSegmentedControl(cx, cy, cw, ch, fovLbls, Math.Clamp(cfg.OverlayArFovMode, 0, 2), 9);
                            if (next != cfg.OverlayArFovMode) { cfg.OverlayArFovMode = next; AppConfig.Save(); }
                        });
                    }
                    else
                    {
                        string[] posLbls = { Loc.T("Inside Overlay", "Внутри оверлея"), Loc.T("Separate Window", "Отдельное окно") };
                        iy = DrawLabeledRow(ix, iy, iw, Loc.T("Placement:", "Расположение:"), (cx, cy, cw, ch) =>
                        {
                            int cur = cfg.OverlayGuideDetached ? 1 : 0;
                            int next = Theme.DrawSegmentedControl(cx, cy, cw, ch, posLbls, cur, 9);
                            if (next != cur)
                            {
                                cfg.OverlayGuideDetached = next == 1;
                                WindowOverlayManager.RefreshMiniSizeIfActive();
                                AppConfig.Save();
                            }
                        });

                        if (cfg.OverlayGuideDetached)
                        {
                            int half = (iw - 8) / 2;
                            if (Theme.DrawVguiCheckbox(ix, iy, half, 24, Loc.T("Click-through lock", "Пропускать клики"), cfg.OverlayGuideClickThrough, true, 10))
                            {
                                cfg.OverlayGuideClickThrough = !cfg.OverlayGuideClickThrough;
                                AppConfig.Save();
                            }
                            if (Theme.DrawButton(ix + half + 8, iy, iw - half - 8, 24, Loc.T("Center below crosshair", "Поставить под прицел"), false, 9))
                            {
                                DetachedGuideOverlayWindow.CenterOnScreen();
                            }
                            iy += 32;
                        }
                    }

                    // 8-Color Old-School Swatch Picker
                    string colLbl = Loc.T($"Color ({Theme.GetGuideColorName(cfg.OverlayGuideGlowColorIndex)}):", $"Цвет ({Theme.GetGuideColorName(cfg.OverlayGuideGlowColorIndex)}):");
                    iy = DrawLabeledRow(ix, iy, iw, colLbl, (cx, cy, cw, ch) =>
                    {
                        int next = Theme.DrawVguiColorSwatches(cx, cy, cw, ch, cfg.OverlayGuideGlowColorIndex);
                        if (next != cfg.OverlayGuideGlowColorIndex)
                        {
                            cfg.OverlayGuideGlowColorIndex = next;
                            AppConfig.Save();
                        }
                    }, 0.58f, 24);
                }
            }
            ly += grp1H + 12;

            if (!cfg.OverlayGuideEnabled)
                return ly;

            // Group 2: Angle & Geometry Sliders
            int grp2H = isAr ? 248 : 254;
            Theme.DrawVguiGroupBox(x, ly, leftW, grp2H, Loc.T("Angle & Geometry", "Угол и геометрия"));
            {
                int ix = x + 12, iw = leftW - 24, iy = ly + 20;

                if (Theme.DrawVguiCheckbox(ix, iy, iw, 22, Loc.T("LJ Decay mode (50° -> 20° per strafe)", "Режим LJ Decay (сужение 50° -> 20°)"), cfg.OverlayGuideUseDecay, true, 10))
                {
                    cfg.OverlayGuideUseDecay = !cfg.OverlayGuideUseDecay;
                    GlobalRawMouseTracker.ResetLiveState();
                    AppConfig.Save();
                }
                iy += 28;

                if (!cfg.OverlayGuideUseDecay)
                {
                    iy = DrawSliderRow(ix, iy, iw, Loc.T("Target sweep angle:", "Целевой угол стрейфа:"),
                        cfg.OverlayGuideTargetDeg, 15f, 70f, 1f, $"{cfg.OverlayGuideTargetDeg:F0}°",
                        ref _dragTargetDeg, v => cfg.OverlayGuideTargetDeg = MathF.Round(v));
                }

                iy = DrawSliderRow(ix, iy, iw, Loc.T("Hit zone tolerance:", "Допуск попадания:"),
                    cfg.OverlayGuideToleranceDeg, 1f, 12f, 0.5f, $"±{cfg.OverlayGuideToleranceDeg:F1}°",
                    ref _dragTolerance, v => cfg.OverlayGuideToleranceDeg = MathF.Round(v * 2f) / 2f);

                if (isAr)
                {
                    iy = DrawSliderRow(ix, iy, iw, Loc.T("Square size:", "Размер квадрата:"),
                        cfg.OverlayArBoxSize, 12f, 80f, 2f, $"{cfg.OverlayArBoxSize}px",
                        ref _dragArSize, v => cfg.OverlayArBoxSize = (int)MathF.Round(v));

                    iy = DrawSliderRow(ix, iy, iw, Loc.T("Line thickness:", "Толщина линий:"),
                        cfg.OverlayArBorderThickness, 1f, 6f, 1f, $"{cfg.OverlayArBorderThickness}px",
                        ref _dragArThick, v => cfg.OverlayArBorderThickness = (int)MathF.Round(v));

                    iy = DrawSliderRow(ix, iy, iw, Loc.T("Vertical offset (Y):", "Смещение по вертикали (Y):"),
                        cfg.OverlayArOffsetY, -200f, 200f, 2f, $"{cfg.OverlayArOffsetY:+0;-0;0}px",
                        ref _dragArOffsetY, v => cfg.OverlayArOffsetY = (int)MathF.Round(v));

                    iy = DrawSliderRow(ix, iy, iw, Loc.T("Opacity:", "Яркость:"),
                        cfg.OverlayGuideActiveOpacity, 0.40f, 1.0f, 0.05f, $"{(int)MathF.Round(cfg.OverlayGuideActiveOpacity * 100f)}%",
                        ref _dragActiveOp, v => cfg.OverlayGuideActiveOpacity = MathF.Round(v * 20f) / 20f);
                }
                else
                {
                    iy = DrawSliderRow(ix, iy, iw, Loc.T("Bar width:", "Ширина полосы:"),
                        cfg.OverlayGuideBarWidth, 140f, 680f, 20f, $"{cfg.OverlayGuideBarWidth}px",
                        ref _dragBarW, v => cfg.OverlayGuideBarWidth = (int)MathF.Round(v));

                    iy = DrawSliderRow(ix, iy, iw, Loc.T("Bar thickness:", "Толщина полосы:"),
                        cfg.OverlayGuideBarThickness, 4f, 24f, 2f, $"{cfg.OverlayGuideBarThickness}px",
                        ref _dragBarH, v => cfg.OverlayGuideBarThickness = (int)MathF.Round(v));

                    iy = DrawSliderRow(ix, iy, iw, Loc.T("Idle dim opacity:", "Тусклость в покое:"),
                        cfg.OverlayGuideIdleOpacity, 0f, 0.65f, 0.05f, $"{(int)MathF.Round(cfg.OverlayGuideIdleOpacity * 100f)}%",
                        ref _dragIdleOp, v => cfg.OverlayGuideIdleOpacity = MathF.Round(v * 20f) / 20f);

                    iy = DrawSliderRow(ix, iy, iw, Loc.T("Active glow opacity:", "Яркость свечения:"),
                        cfg.OverlayGuideActiveOpacity, 0.40f, 1.0f, 0.05f, $"{(int)MathF.Round(cfg.OverlayGuideActiveOpacity * 100f)}%",
                        ref _dragActiveOp, v => cfg.OverlayGuideActiveOpacity = MathF.Round(v * 20f) / 20f);
                }
            }
            ly += grp2H + 12;

            // --- RIGHT COLUMN ---
            int ry = y;

            // 1. Iconic Live Crosshair Appearance Preview Box
            int prevBoxH = 158;
            Theme.DrawVguiGroupBox(rightX, ry, rightW, prevBoxH, Loc.T("Crosshair Appearance (Live)", "Превью прицела (Live)"));
            DrawCrosshairLivePreview(rightX + 12, ry + 20, rightW - 24, prevBoxH - 30, cfg);
            ry += prevBoxH + 12;

            // 2. Visibility & Pacing Checkboxes
            int visH = isAr ? 186 : 136;
            Theme.DrawVguiGroupBox(rightX, ry, rightW, visH, Loc.T("Visibility & Pacing", "Видимость и темп"));
            {
                int ix = rightX + 12, iw = rightW - 24, iy = ry + 20;

                if (isAr)
                {
                    if (Theme.DrawVguiCheckbox(ix, iy, iw, 22, Loc.T("Lead tether hairline to square", "Направляющая нить к квадрату"), cfg.OverlayArTetherLine, true, 10))
                    {
                        cfg.OverlayArTetherLine = !cfg.OverlayArTetherLine;
                        AppConfig.Save();
                    }
                    iy += 26;

                    if (Theme.DrawVguiCheckbox(ix, iy, iw, 22, Loc.T("Dark contrast outline", "Темная обводка (Outline)"), cfg.OverlayArOutline, true, 10))
                    {
                        cfg.OverlayArOutline = !cfg.OverlayArOutline;
                        AppConfig.Save();
                    }
                    iy += 26;
                }
                else
                {
                    if (Theme.DrawVguiCheckbox(ix, iy, iw, 22, Loc.T("Show angle degrees next to bar", "Показывать градусы у полосы"), cfg.OverlayGuideShowDegText, true, 10))
                    {
                        cfg.OverlayGuideShowDegText = !cfg.OverlayGuideShowDegText;
                        AppConfig.Save();
                    }
                    iy += 26;
                }

                if (Theme.DrawVguiCheckbox(ix, iy, iw, 22, Loc.T("Ghost turn-speed pacer", "Гост-указатель идеального темпа"), cfg.OverlayGuideGhostPacer, true, 10))
                {
                    cfg.OverlayGuideGhostPacer = !cfg.OverlayGuideGhostPacer;
                    AppConfig.Save();
                }
                iy += 26;

                if (isAr && cfg.OverlayGuideGhostPacer)
                {
                    iy = DrawSliderRow(ix, iy, iw, Loc.T("Ghost pointer size:", "Размер гост-указателя:"),
                        cfg.OverlayArGhostSize, 4f, 14f, 1f, $"{cfg.OverlayArGhostSize}px",
                        ref _dragArGhostSize, v => cfg.OverlayArGhostSize = (int)MathF.Round(v));
                }

                if (Theme.DrawVguiCheckbox(ix, iy, iw, 22, Loc.T("Red warning on overshoot", "Красный сигнал при перекруте"), cfg.OverlayGuideShowOvershoot, true, 10))
                {
                    cfg.OverlayGuideShowOvershoot = !cfg.OverlayGuideShowOvershoot;
                    AppConfig.Save();
                }
                iy += 26;

                if (Theme.DrawVguiCheckbox(ix, iy, iw, 22, Loc.T("Show even when Mini Overlay hidden", "Показывать без мини-оверлея"), cfg.OverlayGuideAlwaysOnTop, true, 10))
                {
                    cfg.OverlayGuideAlwaysOnTop = !cfg.OverlayGuideAlwaysOnTop;
                    AppConfig.Save();
                }
            }
            ry += visH + 12;

            // 3. Mouse Sensor Filter GroupBox
            int filtH = 96;
            Theme.DrawVguiGroupBox(rightX, ry, rightW, filtH, Loc.T("Mouse Sensor Filter", "Фильтрация мыши"));
            {
                int ix = rightX + 12, iw = rightW - 24, iy = ry + 20;
                iy = DrawSliderRow(ix, iy, iw, Loc.T("Reversal jitter filter:", "Фильтр микро-дерганий:"),
                    cfg.OverlayGuideReversalFilterDeg, 0.3f, 5.0f, 0.1f, $"{cfg.OverlayGuideReversalFilterDeg:F1}°",
                    ref _dragRevFilter, v => cfg.OverlayGuideReversalFilterDeg = MathF.Round(v * 10f) / 10f);

                DrawSliderRow(ix, iy, iw, Loc.T("Idle auto-reset:", "Автосброс в покое:"),
                    cfg.OverlayGuideIdleResetSec, 0.20f, 1.50f, 0.05f, $"{cfg.OverlayGuideIdleResetSec:F2}s",
                    ref _dragIdleReset, v => cfg.OverlayGuideIdleResetSec = MathF.Round(v * 20f) / 20f);
            }
            ry += filtH + 12;

            return Math.Max(ly, ry);
        }

        private static void DrawCrosshairLivePreview(int x, int y, int w, int h, AppConfig cfg)
        {
            int wellH = Math.Max(68, h - 18);
            if (Theme.IsFlatOled)
            {
                Theme.DrawVguiInset(x, y, w, wellH, Theme.BgHudScreen);
            }
            else
            {
                Theme.DrawVguiInset(x, y, w, wellH, new Color((byte)62, (byte)70, (byte)58, (byte)255));
                Raylib.DrawRectangleGradientV(x + 1, y + 1, w - 2, wellH - 2,
                    new Color((byte)82, (byte)92, (byte)78, (byte)255),
                    new Color((byte)40, (byte)46, (byte)38, (byte)255));
            }

            int cx = x + w / 2;
            int cy = y + wellH / 2;
            Color accent = Theme.OldSchoolGuideColors[Math.Clamp(cfg.OverlayGuideGlowColorIndex, 0, Theme.OldSchoolGuideColors.Length - 1)];
            byte opA = (byte)Math.Clamp((int)(255 * cfg.OverlayGuideActiveOpacity), 110, 255);
            Color drawCol = new(accent.R, accent.G, accent.B, opA);

            // Center green reference crosshair
            Color xh = new((byte)82, (byte)245, (byte)82, (byte)255);
            Raylib.DrawLine(cx - 7, cy, cx - 2, cy, xh);
            Raylib.DrawLine(cx + 2, cy, cx + 7, cy, xh);
            Raylib.DrawLine(cx, cy - 7, cx, cy - 2, xh);
            Raylib.DrawLine(cx, cy + 2, cx, cy + 7, xh);

            Theme.BeginClip(x + 2, y + 2, w - 4, wellH - 4);
            if (cfg.OverlayGuideVisualMode == 2)
            {
                int boxSz = Math.Clamp(cfg.OverlayArBoxSize, 12, Math.Min(64, wellH - 24));
                int thick = Math.Clamp(cfg.OverlayArBorderThickness, 1, 5);
                int half = boxSz / 2;
                int sqX = cx + Math.Min(w / 2 - half - 10, Math.Max(half + 24, (int)(cfg.OverlayGuideTargetDeg * 1.9f)));

                // Lead tether hairline
                if (cfg.OverlayArTetherLine && sqX - half - 2 > cx + 13)
                {
                    if (cfg.OverlayArOutline)
                        Raylib.DrawLineEx(new Vector2(cx + 13, cy), new Vector2(sqX - half - 2, cy), 3.0f, new Color((byte)0, (byte)0, (byte)0, (byte)150));
                    Raylib.DrawLine(cx + 13, cy, sqX - half - 2, cy, new Color(drawCol.R, drawCol.G, drawCol.B, (byte)185));
                }

                int bx = sqX - half;
                int by = cy - half;
                if (cfg.OverlayArBoxStyle == 2)
                {
                    Raylib.DrawRectangle(bx, by, boxSz, boxSz, new Color(drawCol.R, drawCol.G, drawCol.B, (byte)(opA / 3)));
                }

                if (cfg.OverlayArBoxStyle == 1)
                {
                    int cLen = Math.Max(4, boxSz / 3);
                    void DrawCornerSet(Color col, int t, int pad)
                    {
                        int x1 = bx - pad, y1 = by - pad, x2 = bx + boxSz + pad, y2 = by + boxSz + pad;
                        Raylib.DrawLineEx(new Vector2(x1, y1 + cLen), new Vector2(x1, y1), t, col);
                        Raylib.DrawLineEx(new Vector2(x1, y1), new Vector2(x1 + cLen, y1), t, col);
                        Raylib.DrawLineEx(new Vector2(x2 - cLen, y1), new Vector2(x2, y1), t, col);
                        Raylib.DrawLineEx(new Vector2(x2, y1), new Vector2(x2, y1 + cLen), t, col);
                        Raylib.DrawLineEx(new Vector2(x1, y2 - cLen), new Vector2(x1, y2), t, col);
                        Raylib.DrawLineEx(new Vector2(x1, y2), new Vector2(x1 + cLen, y2), t, col);
                        Raylib.DrawLineEx(new Vector2(x2 - cLen, y2), new Vector2(x2, y2), t, col);
                        Raylib.DrawLineEx(new Vector2(x2, y2), new Vector2(x2, y2 - cLen), t, col);
                    }
                    if (cfg.OverlayArOutline) DrawCornerSet(new Color((byte)0, (byte)0, (byte)0, (byte)200), thick + 2, 0);
                    DrawCornerSet(drawCol, thick, 0);
                }
                else
                {
                    if (cfg.OverlayArOutline)
                        Raylib.DrawRectangleLinesEx(new Rectangle(bx - 1, by - 1, boxSz + 2, boxSz + 2), thick + 2, new Color((byte)0, (byte)0, (byte)0, (byte)195));
                    Raylib.DrawRectangleLinesEx(new Rectangle(bx, by, boxSz, boxSz), thick, drawCol);
                }

                // Ghost pointer triangle cleanly underneath rail
                if (cfg.OverlayGuideGhostPacer)
                {
                    int gx = cx + (sqX - cx) * 3 / 5;
                    int gs = Math.Clamp(cfg.OverlayArGhostSize, 4, 12);
                    int gy = Math.Min(y + wellH - gs - 4, cy + half + 6);
                    Vector2 pTop = new(gx, gy);
                    Vector2 pL = new(gx - gs * 0.65f, gy + gs);
                    Vector2 pR = new(gx + gs * 0.65f, gy + gs);
                    if (cfg.OverlayArOutline)
                        Raylib.DrawTriangle(new Vector2(gx, gy - 1.5f), new Vector2(pL.X - 1.5f, pL.Y + 1f), new Vector2(pR.X + 1.5f, pR.Y + 1f), new Color((byte)0, (byte)0, (byte)0, (byte)220));
                    Raylib.DrawTriangle(pTop, pL, pR, new Color((byte)82, (byte)245, (byte)120, (byte)245));
                }
            }
            else
            {
                int barW = Math.Min(w - 48, Math.Max(120, cfg.OverlayGuideBarWidth / 2));
                int barH = Math.Clamp(cfg.OverlayGuideBarThickness, 4, 18);
                int bx = cx - barW / 2;
                int by = cy + 16;
                Raylib.DrawRectangle(bx, by, barW, barH, new Color(drawCol.R, drawCol.G, drawCol.B, (byte)140));
                Raylib.DrawRectangleLines(bx, by, barW, barH, drawCol);
                Raylib.DrawLine(cx, by - 3, cx, by + barH + 3, Color.White);
            }
            Theme.EndClip();

            string styleStr = cfg.OverlayGuideVisualMode == 2
                ? $"{(cfg.OverlayGuideUseDecay ? "LJ Decay" : $"{cfg.OverlayGuideTargetDeg:F0}°")} | {cfg.OverlayArBoxSize}px | {Theme.GetGuideColorName(cfg.OverlayGuideGlowColorIndex)}"
                : $"{(cfg.OverlayGuideUseDecay ? "LJ Decay" : $"{cfg.OverlayGuideTargetDeg:F0}°")} | {cfg.OverlayGuideBarWidth}x{cfg.OverlayGuideBarThickness}px";
            Theme.DrawText(Theme.TruncateText(styleStr, w, 9), x, y + wellH + 5, 9, Theme.TextMuted);
        }

        // =========================================================================
        // TAB 1: MINI OVERLAY & FLIGHT TRAJECTORY
        // =========================================================================
        private int DrawTabMiniOverlay(int x, int y, int w, float scale, AppConfig cfg)
        {
            int gap = 14;
            int leftW = (w - gap) / 2;
            int rightW = w - gap - leftW;
            int rightX = x + leftW + gap;

            // Left GroupBox: Mini Overlay Window
            int leftH = 224;
            Theme.DrawVguiGroupBox(x, y, leftW, leftH, Loc.T("Mini Overlay Window", "Окно мини-оверлея"));
            {
                int ix = x + 12, iw = leftW - 24, iy = y + 22;

                if (Theme.DrawVguiCheckbox(ix, iy, iw, 22, Loc.T("Show Mini Overlay (works over CS2 & alongside this window)", "Показывать мини-оверлей (поверх CS2 и с этим окном)"), WindowOverlayManager.IsMini, true, 10))
                    WindowOverlayManager.ToggleMiniOverlay();
                iy += 30;

                string hkName = GlobalHotkeyHelper.GetKeyName(cfg.OverlayToggleHotkeyVk);
                iy = DrawLabeledRow(ix, iy, iw, Loc.T("Global toggle hotkey:", "Хоткей показа оверлея:"), (cx, cy, cw, ch) =>
                {
                    string lbl = IsCapturingHotkey ? Loc.T("Press key... (ESC cancel)", "Нажмите клавишу... (ESC)") : hkName;
                    if (Theme.DrawButton(cx, cy, cw, ch, lbl, IsCapturingHotkey, 10))
                    {
                        IsCapturingHotkey = !IsCapturingHotkey;
                        if (IsCapturingHotkey) GlobalHotkeyHelper.BeginKeyCapture();
                    }
                });

                string[] themeLbls = { Loc.T("Dark (White text)", "Темная (белый)"), Loc.T("Light (Black text)", "Светлая (черный)") };
                iy = DrawLabeledRow(ix, iy, iw, Loc.T("Overlay text theme (F4):", "Тема текста (F4):"), (cx, cy, cw, ch) =>
                {
                    int cur = cfg.OverlayLightTheme ? 1 : 0;
                    int next = Theme.DrawSegmentedControl(cx, cy, cw, ch, themeLbls, cur, 9);
                    if (next != cur) { cfg.OverlayLightTheme = next == 1; AppConfig.Save(); }
                });

                iy = DrawSliderRow(ix, iy, iw, Loc.T($"Overlay scale ({cfg.MiniWindowW}x{cfg.MiniWindowH}):", $"Масштаб ({cfg.MiniWindowW}x{cfg.MiniWindowH}):"),
                    Math.Clamp(cfg.MiniOverlayScale, 0.65f, 1.60f), 0.65f, 1.60f, 0.01f,
                    $"{(int)MathF.Round(cfg.MiniOverlayScale * 100f)}%",
                    ref _dragOverlayScale,
                    v => WindowOverlayManager.ApplyMiniScale(v),
                    () => AppConfig.Save());

                if (Theme.DrawVguiCheckbox(ix, iy, iw, 22, Loc.T("Highlight top Long Jump faults in red", "Выделять главные ошибки Long Jump красным"), cfg.OverlayLjFaultHighlight, true, 10))
                {
                    cfg.OverlayLjFaultHighlight = !cfg.OverlayLjFaultHighlight;
                    AppConfig.Save();
                }
            }

            // Right GroupBox: Flight Trajectory (Path)
            int rightH = cfg.OverlayTrajectoryMode == 1 ? 236 : 112;
            Theme.DrawVguiGroupBox(rightX, y, rightW, rightH, Loc.T("Flight Trajectory (Path)", "Траектория полета (Путь)"));
            {
                int ix = rightX + 12, iw = rightW - 24, iy = y + 22;

                string[] trajLbls = { Loc.T("Inside", "Внутри"), Loc.T("Detached", "Отдельно"), Loc.T("Off", "Выкл") };
                iy = DrawLabeledRow(ix, iy, iw, Loc.T("Display mode:", "Режим отображения:"), (cx, cy, cw, ch) =>
                {
                    int cur = Math.Clamp(cfg.OverlayTrajectoryMode, 0, 2);
                    int next = Theme.DrawSegmentedControl(cx, cy, cw, ch, trajLbls, cur, 10);
                    if (next != cur)
                    {
                        cfg.OverlayTrajectoryMode = next;
                        WindowOverlayManager.RefreshMiniSizeIfActive();
                        AppConfig.Save();
                    }
                });

                if (cfg.OverlayTrajectoryMode == 2)
                {
                    Theme.DrawWrappedText(
                        Loc.T("When Off, trajectory rendering and buffers are completely skipped (zero CPU/RAM usage).", "Когда Выкл, расчет и отрисовка траектории полностью отключены (0 нагрузки на CPU/RAM)."),
                        ix, iy + 2, iw, 9, 3, Theme.TextMuted);
                }
                else if (cfg.OverlayTrajectoryMode == 0)
                {
                    Theme.DrawWrappedText(
                        Loc.T("Rendered compactly on the left side of the Mini Overlay strafe table.", "Рисуется компактно слева от таблицы стрейфов в мини-оверлее."),
                        ix, iy + 2, iw, 9, 3, Theme.TextMuted);
                }
                else
                {
                    if (Theme.DrawVguiCheckbox(ix, iy, iw, 22, Loc.T("Click-through lock (disable drag)", "Пропускать клики сквозь окно пути"), cfg.OverlayTrajClickThrough, true, 10))
                    {
                        cfg.OverlayTrajClickThrough = !cfg.OverlayTrajClickThrough;
                        AppConfig.Save();
                    }
                    iy += 26;

                    if (Theme.DrawVguiCheckbox(ix, iy, iw, 22, Loc.T("Keep visible without Mini Overlay", "Показывать без мини-оверлея"), cfg.OverlayTrajAlwaysOnTop, true, 10))
                    {
                        cfg.OverlayTrajAlwaysOnTop = !cfg.OverlayTrajAlwaysOnTop;
                        AppConfig.Save();
                    }
                    iy += 28;

                    iy = DrawSliderRow(ix, iy, iw, Loc.T("Path window width:", "Ширина окна пути:"),
                        cfg.OverlayTrajWindowW, 70f, 280f, 10f, $"{cfg.OverlayTrajWindowW}px",
                        ref _dragTrajW, v => cfg.OverlayTrajWindowW = (int)MathF.Round(v));

                    iy = DrawSliderRow(ix, iy, iw, Loc.T("Path window height:", "Высота окна пути:"),
                        cfg.OverlayTrajWindowH, 120f, 520f, 10f, $"{cfg.OverlayTrajWindowH}px",
                        ref _dragTrajH, v => cfg.OverlayTrajWindowH = (int)MathF.Round(v));

                    if (Theme.DrawButton(ix, iy, iw, 26, Loc.T("Reset Path Window Position", "Сбросить позицию окна пути"), false, 10))
                        DetachedTrajectoryOverlayWindow.ResetPosition();
                }
            }

            return y + Math.Max(leftH, rightH) + 12;
        }

        // =========================================================================
        // TAB 2: MOUSE, TRAINER & CS2 CONSOLE
        // =========================================================================
        private int DrawTabMouseAndCS2(int x, int y, int w, float scale, AppConfig cfg)
        {
            int gap = 14;
            int leftW = (int)((w - gap) * 0.54f);
            int rightW = w - gap - leftW;
            int rightX = x + leftW + gap;

            // Left Group 1: Mouse Sensitivity
            bool hasProfiles = _cachedProfiles != null && _cachedProfiles.Count > 0;
            int sensBoxH = hasProfiles ? 228 : 176;
            Theme.DrawVguiGroupBox(x, y, leftW, sensBoxH, Loc.T("Mouse Sensitivity (CS2)", "Чувствительность мыши (CS2)"));
            {
                int ix = x + 12, iw = leftW - 24, iy = y + 20;

                iy = DrawSliderRow(ix, iy, iw, Loc.T($"Sensitivity (m_yaw {cfg.YawFactor:F3}):", $"Сенса (m_yaw {cfg.YawFactor:F3}):"),
                    Math.Clamp(cfg.Sensitivity, 0.2f, 5.0f), 0.2f, 5.0f, 0.05f, cfg.Sensitivity.ToString("F2"),
                    ref _dragSens, v => cfg.Sensitivity = MathF.Round(v * 20f) / 20f);

                iy = DrawLabeledRow(ix, iy, iw, Loc.T("Fine step (±0.05):", "Точный шаг (±0.05):"), (cx, cy, cw, ch) =>
                {
                    if (Theme.DrawStepper(cx, cy, cw, ch, cfg.Sensitivity.ToString("F2"), out int d, 10))
                    {
                        cfg.Sensitivity = Math.Clamp(MathF.Round((cfg.Sensitivity + d * 0.05f) * 100f) / 100f, 0.1f, 10.0f);
                        AppConfig.Save();
                    }
                });

                float[] presets = { 1.0f, 1.4f, 1.8f, 2.0f, 2.5f };
                string[] pLbls = { "1.0", "1.4", "1.8", "2.0", "2.5" };
                iy = DrawLabeledRow(ix, iy, iw, Loc.T("Quick presets:", "Быстрые значения:"), (cx, cy, cw, ch) =>
                {
                    int sel = -1;
                    for (int i = 0; i < presets.Length; i++)
                        if (MathF.Abs(cfg.Sensitivity - presets[i]) < 0.01f) { sel = i; break; }
                    int next = Theme.DrawSegmentedControl(cx, cy, cw, ch, pLbls, sel, 10);
                    if (next >= 0 && next != sel) { cfg.Sensitivity = presets[next]; AppConfig.Save(); }
                });

                int bgap = 6;
                int bw = (iw - bgap * 2) / 3;
                if (Theme.DrawButton(ix, iy, bw, 26, Loc.T("Auto-Import CS2", "Авто-импорт CS2"), false, 9))
                {
                    var res = CS2ConfigImporter.TryAutoImport();
                    _cachedProfiles = CS2ConfigImporter.GetDetectedProfiles();
                    if (res.Success)
                    {
                        cfg.Sensitivity = res.Sensitivity;
                        cfg.YawFactor = res.YawFactor;
                        cfg.HasAutoImportedConfig = true;
                        _mouseStatusMessage = res.Message;
                        _mouseStatusSuccess = true;
                        AppConfig.Save();
                    }
                    else
                    {
                        _mouseStatusMessage = res.Message;
                        _mouseStatusSuccess = false;
                    }
                }
                if (Theme.DrawButton(ix + bw + bgap, iy, bw, 26, Loc.T("Pick Config...", "Выбрать файл..."), false, 9))
                    OpenConfigFileDialog(cfg);
                if (Theme.DrawButton(ix + (bw + bgap) * 2, iy, iw - (bw + bgap) * 2, 26, Loc.T("Copy CS2 Cmd", "Копировать CMD"), false, 9))
                {
                    try
                    {
                        string cmd = $"sensitivity {cfg.Sensitivity.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}; m_yaw {cfg.YawFactor.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)}";
                        System.Windows.Forms.Clipboard.SetText(cmd);
                        _mouseStatusMessage = Loc.T($"Copied: {cmd}", $"Скопировано: {cmd}");
                        _mouseStatusSuccess = true;
                    }
                    catch (Exception ex)
                    {
                        _mouseStatusMessage = ex.Message;
                        _mouseStatusSuccess = false;
                    }
                }
                iy += 34;

                if (hasProfiles)
                {
                    Theme.DrawText(Loc.T("Detected Steam accounts:", "Найденные аккаунты Steam:"), ix, iy, 9, Theme.TextMuted);
                    iy += 15;
                    int cnt = Math.Min(_cachedProfiles!.Count, 3);
                    int pw = (iw - (cnt - 1) * 6) / cnt;
                    for (int i = 0; i < cnt; i++)
                    {
                        var p = _cachedProfiles[i];
                        bool isCur = MathF.Abs(cfg.Sensitivity - p.Sensitivity) < 0.01f;
                        if (Theme.DrawButton(ix + i * (pw + 6), iy, pw, 24, $"{p.AccountName} ({p.Sensitivity:F2})", isCur, 9))
                        {
                            cfg.Sensitivity = p.Sensitivity;
                            cfg.YawFactor = p.YawFactor;
                            cfg.HasAutoImportedConfig = true;
                            _mouseStatusMessage = Loc.T($"Applied {p.AccountName}: {p.Sensitivity:F2}", $"Применена сенса {p.AccountName}: {p.Sensitivity:F2}");
                            _mouseStatusSuccess = true;
                            AppConfig.Save();
                        }
                    }
                }
            }

            int ly = y + sensBoxH + 12;

            // Left Group 2: Trainer Parameters
            int trnBoxH = 160;
            Theme.DrawVguiGroupBox(x, ly, leftW, trnBoxH, Loc.T("Trainer Cadence & Trigger", "Параметры тренажера"));
            {
                int ix = x + 12, iw = leftW - 24, iy = ly + 20;

                string[] trigLbls = { Loc.T("Mouse Turn", "По мыши"), Loc.T("A / D Keys", "По A / D") };
                iy = DrawLabeledRow(ix, iy, iw, Loc.T("Strafe reversal trigger:", "Детект разворота:"), (cx, cy, cw, ch) =>
                {
                    int cur = cfg.FreestyleTrigger == ReversalTriggerMode.ByKeyPress ? 1 : 0;
                    int next = Theme.DrawSegmentedControl(cx, cy, cw, ch, trigLbls, cur, 10);
                    if (next != cur)
                    {
                        cfg.FreestyleTrigger = next == 1 ? ReversalTriggerMode.ByKeyPress : ReversalTriggerMode.ByMouseMovement;
                        AppConfig.Save();
                    }
                });

                iy = DrawLabeledRow(ix, iy, iw, Loc.T("Target strafes per jump:", "Цель стрейфов в прыжке:"), (cx, cy, cw, ch) =>
                {
                    if (Theme.DrawStepper(cx, cy, cw, ch, $"{cfg.TargetStrafes}", out int d, 10))
                    {
                        cfg.TargetStrafes = Math.Clamp(cfg.TargetStrafes + d, 4, 14);
                        AppConfig.Save();
                    }
                });

                iy = DrawSliderRow(ix, iy, iw, Loc.T($"Strafe duration ({cfg.CalculatedMetronomeBpm} BPM):", $"Длительность ({cfg.CalculatedMetronomeBpm} BPM):"),
                    cfg.TargetStrafeDurationMs, 65f, 150f, 5f, $"{cfg.TargetStrafeDurationMs:F0}ms",
                    ref _dragStrafeDur, v => cfg.TargetStrafeDurationMs = MathF.Round(v / 5f) * 5f);

                if (Theme.DrawVguiCheckbox(ix, iy, iw, 22, Loc.T("Enable cadence metronome clicks", "Включить метроном ритма стрейфов"), cfg.MetronomeEnabled, true, 10))
                {
                    cfg.MetronomeEnabled = !cfg.MetronomeEnabled;
                    AppConfig.Save();
                }
            }
            ly += trnBoxH + 12;

            // Right Column: CS2 Console (-condebug) & Cybershoke Sync
            int rightH = 260;
            Theme.DrawVguiGroupBox(rightX, y, rightW, rightH, Loc.T("CS2 Console (-condebug) & Cybershoke", "Консоль CS2 (-condebug) и Cybershoke"));
            {
                int ix = rightX + 12, iw = rightW - 24, iy = y + 22;

                bool logOk = !string.IsNullOrEmpty(CS2ConsoleWatcher.ActiveLogPath) && File.Exists(CS2ConsoleWatcher.ActiveLogPath);
                var cs = UserProfile.Instance.Cybershoke;

                Theme.DrawVguiInset(ix, iy, iw, 56, Theme.BgDeepWell);
                string logLine = logOk
                    ? Loc.T($"LOG ACTIVE: {Path.GetFileName(CS2ConsoleWatcher.ActiveLogPath)} ({CS2ConsoleWatcher.EventsCaptured} events)", $"ЛОГ АКТИВЕН: {Path.GetFileName(CS2ConsoleWatcher.ActiveLogPath)} ({CS2ConsoleWatcher.EventsCaptured} соб.)")
                    : Loc.T("LOG NOT FOUND — add -condebug to CS2 launch options", "ЛОГ НЕ НАЙДЕН — добавьте -condebug в параметры запуска CS2");
                Theme.DrawText(Theme.TruncateText(logLine, iw - 16, 9), ix + 8, iy + 9, 9, logOk ? Theme.NeonGreen : Theme.NeonOrange);

                string sidLine = !string.IsNullOrEmpty(cs.SteamId64)
                    ? Loc.T($"STEAM LINKED: {cs.SteamId64}", $"STEAM ПРИВЯЗАН: {cs.SteamId64}")
                    : Loc.T("STEAM: not linked (set in Records & Profile tab)", "STEAM: не привязан (укажите во вкладке Рекорды и профиль)");
                Theme.DrawText(Theme.TruncateText(sidLine, iw - 16, 9), ix + 8, iy + 30, 9, !string.IsNullOrEmpty(cs.SteamId64) ? Theme.NeonCyan : Theme.TextMuted);
                iy += 66;

                if (Theme.DrawVguiCheckbox(ix, iy, iw, 22, Loc.T("Record other players' jumps (spectator) to my profile", "Записывать чужие прыжки (в спектрах) в мой профиль"), cfg.RecordSpectatorJumpsToProfile, true, 10))
                {
                    cfg.RecordSpectatorJumpsToProfile = !cfg.RecordSpectatorJumpsToProfile;
                    AppConfig.Save();
                    CS2ConsoleWatcher.ReScanFullLogFromBeginning();
                }
                iy += 32;

                int half = (iw - 8) / 2;
                if (Theme.DrawButton(ix, iy, half, 26, Loc.T("Select console.log...", "Выбрать console.log..."), false, 9))
                    OpenConsoleLogFileDialog();
                if (Theme.DrawButton(ix + half + 8, iy, iw - half - 8, 26, Loc.T("Rescan Log", "Пересканировать лог"), false, 9))
                {
                    CS2ConsoleWatcher.ReScanFullLogFromBeginning();
                    _syncStatusMessage = Loc.T("Full console.log rescan started.", "Полное сканирование console.log запущено.");
                    _syncStatusSuccess = true;
                }
                iy += 34;

                string syncLbl = CybershokeWebSync.IsSyncing
                    ? Loc.T("Syncing Cybershoke profile...", "Синхронизация профиля...")
                    : Loc.T("Sync Cybershoke Profile Now", "Синхронизировать профиль Cybershoke");
                if (Theme.DrawButton(ix, iy, iw, 28, syncLbl, CybershokeWebSync.IsSyncing, 10, enabled: !CybershokeWebSync.IsSyncing))
                {
                    CybershokeWebSync.StartAutoSync(cs.SteamId64, (ok, msg) =>
                    {
                        _syncStatusMessage = msg;
                        _syncStatusSuccess = ok;
                    });
                }
                iy += 36;

                string statusMsg = !string.IsNullOrEmpty(_syncStatusMessage) ? _syncStatusMessage : _mouseStatusMessage;
                bool statusOk = !string.IsNullOrEmpty(_syncStatusMessage) ? _syncStatusSuccess : _mouseStatusSuccess;
                if (!string.IsNullOrEmpty(statusMsg))
                {
                    Theme.DrawWrappedText(statusMsg, ix, iy, iw, 9, 2, statusOk ? Theme.NeonGreen : Theme.NeonRed);
                }
            }

            return Math.Max(ly, y + rightH + 12);
        }

        // =========================================================================
        // TAB 3: OLD-SCHOOL PALETTES, LANGUAGE, AUDIO & SYSTEM
        // =========================================================================
        private int DrawTabThemeAndSystem(int x, int y, int w, float scale, AppConfig cfg)
        {
            int gap = 14;
            int leftW = (int)((w - gap) * 0.54f);
            int rightW = w - gap - leftW;
            int rightX = x + leftW + gap;

            // Left Group 1: 2-Theme Selector (Olive 2003 + OLED Mono)
            int palBoxH = 112;
            Theme.DrawVguiGroupBox(x, y, leftW, palBoxH, Loc.T("Appearance Theme", "Тема оформления"));
            {
                int ix = x + 12, iw = leftW - 24, iy = y + 22;
                int cardGap = 10;
                int cardH = 74;
                int w2 = (iw - cardGap) / 2;

                for (int i = 0; i < 2; i++)
                {
                    int cx = ix + i * (w2 + cardGap);
                    int cw = (i == 1) ? (iw - w2 - cardGap) : w2;
                    if (Theme.DrawVguiPaletteCard(cx, iy, cw, cardH, i, cfg.OldSchoolPaletteIndex == i))
                    {
                        cfg.OldSchoolPaletteIndex = i;
                        AppConfig.Save();
                    }
                }
            }

            int ly = y + palBoxH + 12;

            // Left Group 2: Language & Interface Scale
            int langBoxH = 136;
            Theme.DrawVguiGroupBox(x, ly, leftW, langBoxH, Loc.T("Language & Interface", "Язык и интерфейс"));
            {
                int ix = x + 12, iw = leftW - 24, iy = ly + 22;

                string[] langLbls = { "English", "Русский" };
                iy = DrawLabeledRow(ix, iy, iw, Loc.T("Interface language:", "Язык интерфейса:"), (cx, cy, cw, ch) =>
                {
                    int cur = cfg.Language == AppLanguage.Ru ? 1 : 0;
                    int next = Theme.DrawSegmentedControl(cx, cy, cw, ch, langLbls, cur, 10);
                    if (next != cur)
                    {
                        cfg.Language = next == 1 ? AppLanguage.Ru : AppLanguage.En;
                        AppConfig.Save();
                        MiniConsoleOverlayWindow.InvalidateRender();
                    }
                });

                float[] uiScales = { 0.9f, 1.0f, 1.1f, 1.2f, 1.3f };
                string[] scLbls = { "0.9x", "1.0x", "1.1x", "1.2x", "1.3x" };
                int curSc = 1;
                for (int i = 0; i < uiScales.Length; i++)
                    if (MathF.Abs(cfg.UiScale - uiScales[i]) < 0.04f) { curSc = i; break; }

                iy = DrawLabeledRow(ix, iy, iw, Loc.T("Window UI scale:", "Масштаб главного окна:"), (cx, cy, cw, ch) =>
                {
                    int next = Theme.DrawSegmentedControl(cx, cy, cw, ch, scLbls, curSc, 10);
                    if (next != curSc) { cfg.UiScale = uiScales[next]; AppConfig.Save(); }
                });

                if (Theme.DrawVguiCheckbox(ix, iy, iw, 22, Loc.T("Show metric tooltips on mouse hover", "Показывать всплывающие подсказки метрик"), cfg.ShowTooltips, true, 10))
                {
                    cfg.ShowTooltips = !cfg.ShowTooltips;
                    AppConfig.Save();
                }
            }
            ly += langBoxH + 12;

            // Right Column: Audio + System & Updates
            int audBoxH = 104;
            Theme.DrawVguiGroupBox(rightX, y, rightW, audBoxH, Loc.T("Audio & Feedback", "Звук и сигналы"));
            {
                int ix = rightX + 12, iw = rightW - 24, iy = y + 22;

                if (Theme.DrawVguiCheckbox(ix, iy, iw, 22, Loc.T("Enable sound effects & metronome", "Включить звуковые эффекты и метроном"), cfg.SoundEnabled, true, 10))
                {
                    cfg.SoundEnabled = !cfg.SoundEnabled;
                    AppConfig.Save();
                }
                iy += 30;

                DrawSliderRow(ix, iy, iw, Loc.T("Master volume:", "Общая громкость:"),
                    cfg.MasterVolume, 0f, 1f, 0.05f, $"{(int)MathF.Round(cfg.MasterVolume * 100f)}%",
                    ref _dragVolume, v => cfg.MasterVolume = MathF.Round(v * 20f) / 20f);
            }

            int ry = y + audBoxH + 12;
            int sysBoxH = 180;
            Theme.DrawVguiGroupBox(rightX, ry, rightW, sysBoxH, Loc.T("System & Updates", "Система и обновления"));
            {
                int ix = rightX + 12, iw = rightW - 24, iy = ry + 22;

                if (Theme.DrawVguiCheckbox(ix, iy, iw, 22, Loc.T("Minimize to system tray on close", "Сворачивать в системный трей при закрытии"), cfg.MinimizeToTrayOnClose, true, 10))
                {
                    cfg.MinimizeToTrayOnClose = !cfg.MinimizeToTrayOnClose;
                    AppConfig.Save();
                }
                iy += 28;

                if (Theme.DrawVguiCheckbox(ix, iy, iw, 22, Loc.T("Check for GitHub updates on startup", "Проверять обновления GitHub при запуске"), cfg.AutoCheckUpdates, true, 10))
                {
                    cfg.AutoCheckUpdates = !cfg.AutoCheckUpdates;
                    AppConfig.Save();
                }
                iy += 34;

                Theme.DrawVguiInset(ix, iy, iw, 28, Theme.BgDeepWell);
                string verLine = $"kzprotool {UpdateManager.CurrentVersion}";
                Theme.DrawText(verLine, ix + 10, iy + (28 - Theme.GetScaledFontSize(10)) / 2, 10, Theme.NeonCyan);
                iy += 36;

                string updLbl = UpdateManager.IsChecking
                    ? Loc.T("Checking GitHub...", "Проверка обновлений...")
                    : Loc.T("Check for Updates", "Проверить обновления");
                if (Theme.DrawButton(ix, iy, iw, 28, updLbl, false, 10, enabled: !UpdateManager.IsChecking))
                    _ = UpdateManager.CheckForUpdatesAsync(false);

                if (!string.IsNullOrEmpty(UpdateManager.StatusMessage))
                {
                    Theme.DrawWrappedText(UpdateManager.StatusMessage, ix, iy + 32, iw, 9, 2, Theme.NeonCyan);
                }
            }
            ry += sysBoxH + 12;

            return Math.Max(ly, ry);
        }

        // =========================================================================
        // FILE DIALOG HELPERS
        // =========================================================================
        private void OpenConfigFileDialog(AppConfig cfg)
        {
            if (Interlocked.Exchange(ref _fileDialogOpenFlag, 1) == 1) return;
            var t = new Thread(() =>
            {
                try
                {
                    using var ofd = new System.Windows.Forms.OpenFileDialog
                    {
                        Title = Loc.T("Select CS2 config file (vcfg / cfg)", "Выберите файл конфига CS2 (vcfg / cfg)"),
                        Filter = "CS2 Config (*.vcfg;*.cfg)|*.vcfg;*.cfg|All files (*.*)|*.*",
                        CheckFileExists = true
                    };
                    if (ofd.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    {
                        var res = CS2ConfigImporter.ParseConfigFile(ofd.FileName);
                        if (res.Success)
                        {
                            cfg.Sensitivity = res.Sensitivity;
                            cfg.YawFactor = res.YawFactor;
                            cfg.HasAutoImportedConfig = true;
                            _mouseStatusMessage = res.Message;
                            _mouseStatusSuccess = true;
                            AppConfig.Save();
                        }
                        else
                        {
                            _mouseStatusMessage = res.Message;
                            _mouseStatusSuccess = false;
                        }
                    }
                }
                catch (Exception ex)
                {
                    _mouseStatusMessage = ex.Message;
                    _mouseStatusSuccess = false;
                }
                finally
                {
                    Volatile.Write(ref _fileDialogOpenFlag, 0);
                }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }

        private void OpenConsoleLogFileDialog()
        {
            if (Interlocked.Exchange(ref _fileDialogOpenFlag, 1) == 1) return;
            var t = new Thread(() =>
            {
                try
                {
                    using var ofd = new System.Windows.Forms.OpenFileDialog
                    {
                        Title = Loc.T("Select Counter-Strike 2 console.log", "Выберите файл console.log Counter-Strike 2"),
                        Filter = "CS2 Console Log (console.log;*.log;*.txt)|console.log;*.log;*.txt|All files (*.*)|*.*",
                        CheckFileExists = true
                    };
                    if (ofd.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    {
                        AppConfig.Instance.CustomConsoleLogPath = ofd.FileName;
                        AppConfig.Save();
                        CS2ConsoleWatcher.ReScanFullLogFromBeginning();
                        _syncStatusMessage = Loc.T($"Selected log: {Path.GetFileName(ofd.FileName)}", $"Выбран лог: {Path.GetFileName(ofd.FileName)}");
                        _syncStatusSuccess = true;
                    }
                }
                catch { }
                finally
                {
                    Volatile.Write(ref _fileDialogOpenFlag, 0);
                }
            });
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
        }
    }
}
