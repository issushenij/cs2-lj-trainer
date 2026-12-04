using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using LJTrainer.Core;
using LJTrainer.UI;

namespace LJTrainer.Tests
{
    public static class PhysicsTests
    {
        public static bool RunTests()
        {
            Console.WriteLine("[TESTS] Running Core Physics, JumpStats, Config, and Console Parser verification...");

            // Test 1: Ground Pre-speed cap (exercise both acceleration from 0 and clamping above 276.0)
            var physics = SourcePhysics.Instance;
            Vector3 vel = new Vector3(310.0f, 0, 0);
            Vector3 wishDir = new Vector3(1, 0, 0);
            float dt = 1.0f / 128.0f;

            for (int i = 0; i < 60; i++)
            {
                vel = physics.AccelerateGround(vel, wishDir, 250.0f, 5.2f, dt, 276.0f);
            }

            float spd = MathF.Sqrt(vel.X * vel.X + vel.Y * vel.Y);
            if (spd > 276.001f || spd < 240.0f)
            {
                Console.WriteLine($"[FAIL] Ground pre-speed cap failed: {spd:F2} (expected <= 276.0 and >= 240.0)");
                return false;
            }
            Console.WriteLine($"[PASS] Ground pre-speed cap verified: {spd:F2} <= 276.0");

            // Test 2: Air Accelerate Gain, Efficiency, and Counter-Strafe Detection
            Vector3 airVel = new Vector3(275.0f, 0, 0);
            // Analytical optimal Source Engine strafe angle: cos(theta) = (wishSpeed - a) / v
            float aStep = MathF.Min(30.0f, 100.0f * 30.0f * dt);
            float optThetaRad = MathF.Acos((30.0f - aStep) / 275.0f);
            float optViewYawDeg = (MathF.PI * 0.5f - optThetaRad) * (180.0f / MathF.PI); // Turned slightly into velocity for 100% GainEff
            Vector3 optWishDir = SourcePhysics.GetWishDirection(optViewYawDeg, keyA: false, keyD: true, keyW: false, keyS: false);
            var (newVel, gain, loss, maxGain, gainEff, isBad, angRatio) =
                physics.AccelerateAir(airVel, optWishDir, 30.0f, 100.0f, dt, 1.8f);

            if (gain <= 1.0f || newVel.Length() <= airVel.Length() || loss > 0.001f || isBad || gainEff < 99.0f)
            {
                Console.WriteLine($"[FAIL] Air accelerate optimal turn failed: gain={gain:F3}, loss={loss:F3}, eff={gainEff:F1}%, isBad={isBad}");
                return false;
            }
            Console.WriteLine($"[PASS] Air accelerate optimal turn: +{gain:F3} u/s (max={maxGain:F3}), GainEff={gainEff:F1}%, AngRatio={angRatio:F2}");

            // Counter-strafe test: wishDir opposes current velocity
            Vector3 counterWish = new Vector3(-1.0f, 0, 0);
            var (_, cGain, cLoss, _, _, cIsBad, _) =
                physics.AccelerateAir(airVel, counterWish, 30.0f, 100.0f, dt, -2.5f);
            if (cLoss <= 0.0f || !cIsBad)
            {
                Console.WriteLine($"[FAIL] Counter-strafe did not trigger speed loss / bad angle: gain={cGain:F3}, loss={cLoss:F3}, isBad={cIsBad}");
                return false;
            }
            Console.WriteLine($"[PASS] Counter-strafe penalty verified: loss={cLoss:F3} u/s, isBad={cIsBad}");

            // Test 3: JumpStats Engine realistic flight simulation
            var samples = new List<TickSample>();
            Vector3 pos = Vector3.Zero;
            Vector3 v = new Vector3(275.0f, 0, 301.993f); // Real CS2 jump impulse (~57u height, ~0.755s airtime)
            float yawDeg = 0.0f;

            for (int tick = 0; tick < 140; tick++)
            {
                if (tick > 2 && pos.Z <= 0.0f) break;

                bool isRight = (tick / 14) % 2 == 0;
                float turnYaw = isRight ? 1.8f : -1.8f;
                yawDeg += turnYaw;
                Vector3 wDir = SourcePhysics.GetWishDirection(yawDeg, keyA: !isRight, keyD: isRight, keyW: false, keyS: false);

                var (vNext, g, l, mg, eff, bad, ar) = physics.AccelerateAir(v, wDir, 30.0f, 100.0f, dt, turnYaw);
                v = vNext;
                pos += v * dt;
                v.Z -= 800.0f * dt;

                samples.Add(new TickSample
                {
                    TickIndex = tick,
                    Time = tick * dt,
                    Position = pos,
                    Velocity = v,
                    Speed2D = MathF.Sqrt(v.X * v.X + v.Y * v.Y),
                    MouseDeltaYaw = turnYaw,
                    KeyA = !isRight,
                    KeyD = isRight,
                    KeyW = false,
                    KeyCrouch = tick > 75,
                    IsSync = !bad,
                    IsOverlap = false,
                    IsDeadAir = false,
                    Gain = g,
                    Loss = l,
                    GainEfficiency = eff,
                    TheoreticalMaxGain = mg,
                    AngRatio = ar
                });
            }

            var result = JumpStatsEngine.CalculateJumpStats(samples, 275.0f, 0.0f, PhysicsMode.CKZ);
            if (result.StrafeCount < 4 || result.Distance < 200.0f || result.ApexHeight < 40.0f || string.IsNullOrEmpty(result.Tier))
            {
                Console.WriteLine($"[FAIL] JumpStatsEngine unexpected output: Dist={result.Distance:F2}, Strafes={result.StrafeCount}, Apex={result.ApexHeight:F2}, Tier={result.Tier}");
                return false;
            }
            Console.WriteLine($"[PASS] JumpStats calculated: Dist={result.Distance:F2}u, Apex={result.ApexHeight:F1}u, Strafes={result.StrafeCount}, AvgSync={result.AvgSync:F1}%, Tier={result.Tier}");

            // Test 4: CS2 Config Importer (comments & last-assignment-wins)
            string tempCfg = Path.Combine(Path.GetTempPath(), $"ljtrainer_test_{Guid.NewGuid():N}.cfg");
            try
            {
                File.WriteAllText(tempCfg,
                    "// sensitivity 9.99\n" +
                    "sensitivity \"1.25\" // old value\n" +
                    "m_yaw 0.0165\n" +
                    "sensitivity 2.15 // active value\n" +
                    "// m_yaw 0.099\n");

                var parseRes = CS2ConfigImporter.ParseConfigFile(tempCfg);
                if (!parseRes.Success || MathF.Abs(parseRes.Sensitivity - 2.15f) > 0.001f || MathF.Abs(parseRes.YawFactor - 0.0165f) > 0.0001f)
                {
                    Console.WriteLine($"[FAIL] CS2ConfigImporter ParseConfigFile failed: Success={parseRes.Success}, Sens={parseRes.Sensitivity}, Yaw={parseRes.YawFactor}");
                    return false;
                }
                Console.WriteLine($"[PASS] CS2ConfigImporter ParseConfigFile verified: Sens={parseRes.Sensitivity:F2}, Yaw={parseRes.YawFactor:F4}");
            }
            finally
            {
                if (File.Exists(tempCfg)) File.Delete(tempCfg);
            }

            // Test 5: CS2 Console Strafe Row Parser (including WidthDeg, AvgGain, GainEff, AngRatio)
            string row1 = "1.     63.51%     +15.80     -0.00     282.05     17.11%      36.49%        0.00%       0.00%       63.32°      0.93        53.71%      -0.25 | -0.03 |  0.03 ";
            string row8 = "8.     41.67%     +3.00      -0.00     328.99     12.08%      16.67%        0.00%      41.67%       12.92°      0.25        18.24%      -0.69 | -0.31 | -0.22 ";

            if (!CS2ConsoleWatcher.TryParseStrafeRow(row1, out var d1) || d1 == null)
            {
                Console.WriteLine("[FAIL] CS2ConsoleWatcher.TryParseStrafeRow failed to parse strafe row 1.");
                return false;
            }
            if (d1.StrafeIndex != 0 || MathF.Abs(d1.Sync - 63.51f) > 0.01f || MathF.Abs(d1.WidthDeg - 63.32f) > 0.01f ||
                MathF.Abs(d1.AvgGain - 0.93f) > 0.01f || MathF.Abs(d1.GainEff - 53.71f) > 0.01f ||
                MathF.Abs(d1.AngRatioAvg - (-0.25f)) > 0.01f || MathF.Abs(d1.AngRatioMax - 0.03f) > 0.01f)
            {
                Console.WriteLine($"[FAIL] Strafe row 1 values mismatch: idx={d1.StrafeIndex}, width={d1.WidthDeg}, avgGain={d1.AvgGain}, eff={d1.GainEff}, ratio={d1.AngRatioAvg}|{d1.AngRatioMed}|{d1.AngRatioMax}");
                return false;
            }

            if (!CS2ConsoleWatcher.TryParseStrafeRow(row8, out var d8) || d8 == null || d8.StrafeIndex != 7 || MathF.Abs(d8.DeadAir - 41.67f) > 0.01f || MathF.Abs(d8.WidthDeg - 12.92f) > 0.01f)
            {
                Console.WriteLine("[FAIL] CS2ConsoleWatcher.TryParseStrafeRow failed to parse strafe row 8.");
                return false;
            }
            Console.WriteLine($"[PASS] CS2 Console Strafe Parser verified: S1 Width={d1.WidthDeg:F2} deg, Eff={d1.GainEff:F2}%, S8 DeadAir={d8.DeadAir:F2}%");

            // Test 6: Canonical Tier Threshold consistency
            var (tierGod, _, _, _) = ProfileModal.GetKzTier("Long Jump", 275.5f);
            var (tierOwn, _, _, _) = ProfileModal.GetKzTier("Long Jump", 280.5f);
            if (tierGod != "GODLIKE" || tierOwn != "OWNAGE")
            {
                Console.WriteLine($"[FAIL] ProfileModal.GetKzTier mismatch: 275.5={tierGod} (expected GODLIKE), 280.5={tierOwn} (expected OWNAGE)");
                return false;
            }
            Console.WriteLine($"[PASS] Canonical Tier Classification verified: 275.5u -> {tierGod}, 280.5u -> {tierOwn}");

            // Test 7: Strafe Direction Resolution (A vs D) from real CS2 KZ console LEFT KEY / RIGHT KEY sequences
            var leftStartJump = new CS2ConsoleEvent
            {
                Strafes = 3,
                LeftKeySequence = "LLLL ................L LLLLLLLLLLLLLLLLLLLLLLLLL",
                RightKeySequence = ".... RRRRRRRRRRRRRRRR. ........................."
            };
            bool[] dirsA = CS2ConsoleWatcher.ResolveStrafeDirections(leftStartJump, 3);
            if (dirsA.Length != 3 || dirsA[0] != false || dirsA[1] != true || dirsA[2] != false)
            {
                Console.WriteLine($"[FAIL] ResolveStrafeDirections failed for A-start jump: [{string.Join(",", dirsA)}]");
                return false;
            }
            var rightStartJump = new CS2ConsoleEvent
            {
                Strafes = 2,
                LeftKeySequence = "......L LLLLL.",
                RightKeySequence = "RRRRRR. .....R"
            };
            bool[] dirsD = CS2ConsoleWatcher.ResolveStrafeDirections(rightStartJump, 2);
            if (dirsD.Length != 2 || dirsD[0] != true || dirsD[1] != false)
            {
                Console.WriteLine($"[FAIL] ResolveStrafeDirections failed for D-start jump: [{string.Join(",", dirsD)}]");
                return false;
            }
            Console.WriteLine("[PASS] CS2 Console Strafe Direction Resolver verified: A-start -> [A,D,A], D-start -> [D,A]");

            // Test 8: Calibrated LongJumpAnalyzer weights & edge cases
            // 8a. Non-LJ (Bunnyhop) must never be flagged
            var bhopEvt = new CS2ConsoleEvent { IsJumpStat = true, JumpType = "Bunnyhop", ModeTag = "CKZ", PreSpeed = 240f, Airpath = 1.08f, AvgGainEff = 35f };
            if (LongJumpAnalyzer.Analyze(bhopEvt, 6).IsApplicable)
            {
                Console.WriteLine("[FAIL] LongJumpAnalyzer must ignore non-LongJump events (Bunnyhop).");
                return false;
            }

            // 8b. Elite CKZ LJ (280.46u, AP 1.026, S8 48% DeadAir) must produce ZERO false positives
            var eliteLj = new CS2ConsoleEvent
            {
                IsJumpStat = true, JumpType = "Long Jump", ModeTag = "CKZ",
                Distance = 280.46f, PreSpeed = 275.4f, MaxSpeed = 361.5f, Strafes = 8,
                Sync = 82f, Airpath = 1.026f, AvgGainEff = 62.5f, Height = 55.83f,
                Crouched = 0.12f, CrouchedLand = 0.12f, WReleased = true,
                RawLine = "0.12/0.12 Crouched | 55.83 Height | ✓ W",
                StrafeBreakdown = new List<StrafeDetail>
                {
                    new() { StrafeIndex=0, Sync=91, Gain=16.8f, Loss=0, AirtimePct=13.6f, BadAngles=7, WidthDeg=68, GainEff=78.7f, AngRatioAvg=-0.05f },
                    new() { StrafeIndex=1, Sync=92, Gain=13.8f, Loss=0, AirtimePct=12.8f, BadAngles=6, WidthDeg=46, GainEff=72.4f, AngRatioAvg=-0.14f },
                    new() { StrafeIndex=2, Sync=88, Gain=11.5f, Loss=0, AirtimePct=11.8f, BadAngles=8, WidthDeg=36, GainEff=68.0f, AngRatioAvg=-0.16f },
                    new() { StrafeIndex=3, Sync=89, Gain=11.2f, Loss=0, AirtimePct=11.8f, BadAngles=9, WidthDeg=35, GainEff=66.5f, AngRatioAvg=-0.18f },
                    new() { StrafeIndex=4, Sync=90, Gain=10.2f, Loss=0, AirtimePct=11.1f, BadAngles=8, WidthDeg=32, GainEff=68.3f, AngRatioAvg=-0.16f },
                    new() { StrafeIndex=5, Sync=89, Gain=9.6f,  Loss=0, AirtimePct=11.2f, BadAngles=9, WidthDeg=30, GainEff=66.2f, AngRatioAvg=-0.17f },
                    new() { StrafeIndex=6, Sync=86, Gain=8.4f,  Loss=0, AirtimePct=10.9f, BadAngles=12, WidthDeg=26, GainEff=61.5f, AngRatioAvg=-0.19f },
                    new() { StrafeIndex=7, Sync=46, Gain=4.2f,  Loss=0, AirtimePct=13.9f, DeadAir=48, WidthDeg=15, GainEff=27.0f, AngRatioAvg=-0.49f }
                }
            };
            var eliteRep = LongJumpAnalyzer.Analyze(eliteLj, 8);
            if (eliteRep.HasAnyFault)
            {
                Console.WriteLine($"[FAIL] Elite 280.46u LJ triggered false positive! Note='{eliteRep.ComplexNote}'");
                return false;
            }

            // 8c. High Airpath (1.044) caused by wide S1 (93 deg) -> flags AP and S1.WID
            var wideApLj = new CS2ConsoleEvent
            {
                IsJumpStat = true, JumpType = "Long Jump", ModeTag = "CKZ",
                Distance = 272.46f, PreSpeed = 276.0f, MaxSpeed = 365.0f, Strafes = 8,
                Sync = 82f, Airpath = 1.044f, AvgGainEff = 65.5f, Height = 55.83f,
                Crouched = 0.12f, CrouchedLand = 0.12f,
                StrafeBreakdown = new List<StrafeDetail>
                {
                    new() { StrafeIndex=0, Sync=88, Gain=16.8f, Loss=0, AirtimePct=17f, WidthDeg=93, GainEff=66f },
                    new() { StrafeIndex=1, Sync=92, Gain=14.1f, Loss=0, AirtimePct=12f, WidthDeg=53, GainEff=78f }
                }
            };
            var apRep = LongJumpAnalyzer.Analyze(wideApLj, 2);
            if (!apRep.ApRed || (apRep.StrafeFlags[0] & StrafeFaultCells.Wid) == 0)
            {
                Console.WriteLine("[FAIL] High Airpath (1.044) + S1 Width 93 deg failed to highlight AP & S1.WID.");
                return false;
            }

            // 8d. Missed landing crouch (CrouchedLand = 0) -> flags H + ComplexNote 'недоприсед'
            var noCrouchLj = new CS2ConsoleEvent
            {
                IsJumpStat = true, JumpType = "Long Jump", ModeTag = "CKZ",
                Distance = 268.4f, PreSpeed = 275.8f, MaxSpeed = 359f, Strafes = 8,
                Sync = 85f, Airpath = 1.024f, AvgGainEff = 66f, Height = 55.83f,
                Crouched = 0.0f, CrouchedLand = 0.0f, RawLine = "0.00/0.00 Crouched | 55.83 Height"
            };
            var crRep = LongJumpAnalyzer.Analyze(noCrouchLj, 8);
            if (!crRep.HeightRed || string.IsNullOrEmpty(crRep.ComplexNote))
            {
                Console.WriteLine("[FAIL] Missed landing crouch failed to highlight H + complex note.");
                return false;
            }

            // 8e. Hidden slow mouse turn on S2 (clean Sync 96%, 0% BA, AngRatioAvg -0.38, GainEff 45%) -> flags S2.GAIN/WID + note
            var underTurnLj = new CS2ConsoleEvent
            {
                IsJumpStat = true, JumpType = "Long Jump", ModeTag = "CKZ",
                Distance = 273.5f, PreSpeed = 276.0f, MaxSpeed = 351f, Strafes = 8,
                Sync = 89f, Airpath = 1.020f, AvgGainEff = 58f, Height = 55.83f,
                Crouched = 0.12f, CrouchedLand = 0.12f,
                StrafeBreakdown = new List<StrafeDetail>
                {
                    new() { StrafeIndex=0, Sync=92, Gain=16.5f, Loss=0, AirtimePct=13f, WidthDeg=66, GainEff=76f, AngRatioAvg=-0.05f },
                    new() { StrafeIndex=1, Sync=96, Gain=8.5f,  Loss=0, AirtimePct=14f, WidthDeg=32, GainEff=45f, AngRatioAvg=-0.38f },
                    new() { StrafeIndex=2, Sync=90, Gain=11.5f, Loss=0, AirtimePct=12f, WidthDeg=36, GainEff=68f, AngRatioAvg=-0.12f },
                    new() { StrafeIndex=3, Sync=90, Gain=11.0f, Loss=0, AirtimePct=12f, WidthDeg=35, GainEff=67f, AngRatioAvg=-0.14f }
                }
            };
            var utRep = LongJumpAnalyzer.Analyze(underTurnLj, 4);
            if ((utRep.StrafeFlags[1] & (StrafeFaultCells.Gain | StrafeFaultCells.Wid)) == 0 || string.IsNullOrEmpty(utRep.ComplexNote))
            {
                Console.WriteLine("[FAIL] Clean-sync under-turn on S2 failed to highlight S2.GAIN/WID + complex note.");
                return false;
            }
            Console.WriteLine($"[PASS] LongJumpAnalyzer verified (BHOP ignored, Elite clean, AP+WID, Crouch='{crRep.ComplexNote}', UnderTurn='{utRep.ComplexNote}')");

            // 9. PB History strict separation (Distance PBs vs Block PBs vs SW/BW) & legacy migration
            var kzProf = new CybershokeKzProfile();
            // Simulate legacy mixed history order (newest inserted at 0, like user screenshot)
            kzProf.PBHistory.Add(new PBHistoryRecord { TimestampStr = "04.12.2026 08:54", JumpType = "Bunnyhop", Distance = 289.51f, BlockDistance = 280f, Strafes = 8, Sync = 90f, PreSpeed = 290f });
            kzProf.PBHistory.Add(new PBHistoryRecord { TimestampStr = "04.12.2026 08:04", JumpType = "Bunnyhop (SW)", Distance = 220.13f, BlockDistance = 0f, Strafes = 3, Sync = 0f, PreSpeed = 252f });
            kzProf.PBHistory.Add(new PBHistoryRecord { TimestampStr = "02.12.2026 08:34", JumpType = "Bunnyhop", Distance = 286.89f, BlockDistance = 244f, Strafes = 8, Sync = 92f, PreSpeed = 287f });
            kzProf.PBHistory.Add(new PBHistoryRecord { TimestampStr = "02.12.2026 06:05", JumpType = "Bunnyhop", Distance = 292.05f, BlockDistance = 0f, Strafes = 9, Sync = 84f, PreSpeed = 292f });
            kzProf.SanitizeAndMigratePBHistory();

            var fwdDist = kzProf.GetDistancePBHistory("Bunnyhop", "FWD");
            var fwdBlk = kzProf.GetBlockPBHistory("Bunnyhop", "FWD");
            var swDist = kzProf.GetDistancePBHistory("Bunnyhop", "SW");
            if (fwdDist.Count != 1 || MathF.Abs(fwdDist[0].Distance - 292.05f) > 0.01f)
            {
                Console.WriteLine($"[FAIL] FWD Distance PB history corrupted: count={fwdDist.Count}, top={(fwdDist.Count > 0 ? fwdDist[0].Distance : 0f)}");
                return false;
            }
            if (fwdBlk.Count != 2 || MathF.Abs(fwdBlk[0].BlockDistance - 280f) > 0.01f || MathF.Abs(fwdBlk[1].BlockDistance - 244f) > 0.01f || MathF.Abs(fwdBlk[0].BlockDelta - 36f) > 0.01f)
            {
                Console.WriteLine($"[FAIL] FWD Block PB history ordering/delta failed: count={fwdBlk.Count}");
                return false;
            }
            if (swDist.Count != 1 || MathF.Abs(swDist[0].Distance - 220.13f) > 0.01f)
            {
                Console.WriteLine($"[FAIL] SW Distance PB separation failed: count={swDist.Count}");
                return false;
            }
            Console.WriteLine("[PASS] PBHistory separation & migration verified (FWD Dist=292.05u, FWD Blocks=[280 (+36), 244], SW Dist=220.13u)");

            // 10. Strict nick matching, bogus token rejection, and elite spectator study-dump thresholds
            if (!CS2ConsoleWatcher.IsPlayerMatch("issushenij", "issushenij") ||
                !CS2ConsoleWatcher.IsPlayerMatch("[KZ] issushenij", "issushenij") ||
                CS2ConsoleWatcher.IsPlayerMatch("other_player", "issushenij") ||
                CS2ConsoleWatcher.IsPlayerMatch("pro_jumper", "PRO") ||
                !CybershokeKzProfile.IsBogusNickToken("PRO"))
            {
                Console.WriteLine("[FAIL] Strict player nick matching / bogus token guard failed.");
                return false;
            }
            if (!CS2ConsoleWatcher.IsEliteStudyJump("Long Jump", 284.5f) ||
                CS2ConsoleWatcher.IsEliteStudyJump("Long Jump", 279.0f) ||
                !CS2ConsoleWatcher.IsEliteStudyJump("Weird Jump", 290.1f) ||
                CS2ConsoleWatcher.IsEliteStudyJump("Weird Jump", 286.0f) ||
                !CS2ConsoleWatcher.IsEliteStudyJump("Multi Bunnyhop", 296.2f) ||
                CS2ConsoleWatcher.IsEliteStudyJump("Multi Bunnyhop", 292.0f))
            {
                Console.WriteLine("[FAIL] Elite foreign study-dump threshold check failed.");
                return false;
            }
            Console.WriteLine("[PASS] Strict nick filter & elite spectator dump thresholds verified (LJ 284+, WJ 290+, MBH 296+)");

            Console.WriteLine("[SUCCESS] All core physics, config, and console parser tests passed!");
            return true;
        }
    }
}
