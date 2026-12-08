// -labmapupdate makes the host and the clients behave like the PC of a separate player. A bug where the game state depends on the frame
// or on the camera then becomes a desync. Use System.Random here, never Verse.Rand. Frame code must not change the
// synced random sequence. This class moves the camera and paces the frames. In batch mode, LabHeadless skips the drawing.
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace MpLab
{
    public static class LabMapUpdate
    {
        // Follow: a vehicle or a colonist. Corner: a map corner, for a few minutes. Wander: a random cell every few seconds.
        enum CameraMode { Follow, Corner, Wander }

        // The frame rate, the frame time jitter, the zoom and the camera of one role.
        sealed class RoleViewProfile
        {
            public readonly int Fps, JitterMs;
            public readonly float Zoom;
            public readonly CameraMode Camera;

            public RoleViewProfile(int fps, int jitterMs, float zoom, CameraMode camera)
            {
                Fps = fps; JitterMs = jitterMs; Zoom = zoom; Camera = camera;
            }
        }

        // Index 0 is the host, N is clientN. Another role name hashes into the table.
        static readonly RoleViewProfile[] ViewProfileByRole =
        {
            new RoleViewProfile(60, 4, 24f, CameraMode.Follow),
            new RoleViewProfile(20, 25, 14f, CameraMode.Corner),
            new RoleViewProfile(144, 10, 40f, CameraMode.Wander),
            new RoleViewProfile(30, 16, 20f, CameraMode.Follow),
            new RoleViewProfile(45, 8, 30f, CameraMode.Corner),
            new RoleViewProfile(90, 30, 11f, CameraMode.Wander),
        };
        const float StateLogSeconds = 60f;

        // Prepatcher scans this type before Multiplayer.dll loads, so no field or lambda here uses a Multiplayer type (docs/lab-reference.md).
        static System.Random random;
        static RoleViewProfile view;
        static int roleIndex, frames, hitches, mapSwitches, emulatedReads;
        static float hitchChance, nextFpsChange, nextCameraMove, nextMapSwitch, nextFollowPick;
        // The real time of the last MAPUPDATE state line. Null before the first line.
        static float? lastLog;
        static IntVec3 cameraCell = IntVec3.Invalid;
        // The map that the camera showed in the last frame. Null before the first frame.
        static int? cameraMapId;
        static Thing followed;
        static bool viewLogged;
        static readonly HashSet<string> swallowed = new HashSet<string>();
        static readonly List<Pawn> viewPawns = new List<Pawn>();

        public static void Apply(Harmony harmony, string role, bool isHost)
        {
            roleIndex = ParseRoleIndex(role, isHost);
            random = new System.Random(GenText.StableStringHash("labmapupdate:" + role));
            view = ViewProfileByRole[roleIndex % ViewProfileByRole.Length];
            hitchChance = roleIndex == 0 ? 0.003f : 0.012f;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = view.Fps;
            harmony.Patch(AccessTools.Method(typeof(Root), nameof(Root.Update)), postfix: new HarmonyMethod(typeof(LabMapUpdate), nameof(FramePost)) { priority = Priority.Last });
            LabHarness.LogEvent($"MAPUPDATE mode on: role#{roleIndex} fps={view.Fps} jitter=0..{view.JitterMs}ms hitch={hitchChance:P1} cam={view.Camera} zoom={view.Zoom}");
        }

        static int ParseRoleIndex(string role, bool isHost)
        {
            if (isHost) return 0;
            string prefix = LabHarness.ClientRolePrefix;
            if (role != null && role.StartsWith(prefix) && int.TryParse(role.Substring(prefix.Length), out int number) && number > 0) return number;
            return 1 + (int)((uint)GenText.StableStringHash(role ?? "") % (uint)(ViewProfileByRole.Length - 1));
        }

        // ---- Every frame after Root.Update: outside ticks and commands, like the input of a player.
        static void FramePost()
        {
            if (Current.ProgramState != ProgramState.Playing || LongEventHandler.AnyEventNowOrWaiting || Find.Maps.NullOrEmpty()) return;
            float now = Time.realtimeSinceStartup;
            frames++;
            try
            {
                SwitchMap(now);
                MoveCamera(now);
                EmulateDrawReads();
            }
            catch (Exception e) { LabHarness.LogEvent("MAPUPDATE frame step failed: " + e.Message); }
            if (!lastLog.HasValue || now - lastLog.Value > StateLogSeconds)
            {
                lastLog = now;
                LogState();
            }
            Pace(now);
        }

        static void Pace(float now)
        {
            if (now > nextFpsChange)
            {
                nextFpsChange = now + 20f + random.Next(0, 40);
                Application.targetFrameRate = Mathf.Max(10, (int)(view.Fps * (0.5 + random.NextDouble())));
            }
            int sleepMilliseconds = view.JitterMs > 0 ? random.Next(0, view.JitterMs + 1) : 0;
            if (random.NextDouble() < hitchChance) { sleepMilliseconds += random.Next(150, 450); hitches++; }
            if (sleepMilliseconds > 0) System.Threading.Thread.Sleep(sleepMilliseconds);
        }

        static void SwitchMap(float now)
        {
            var maps = Find.Maps;
            if (maps.Count < 2 || now < nextMapSwitch) return;
            nextMapSwitch = now + 60f + random.Next(0, 60);
            int mapIndex = (roleIndex + mapSwitches) % maps.Count;
            mapSwitches++;
            Map target = maps[mapIndex];
            if (target == null || target == Find.CurrentMap) return;
            Current.Game.CurrentMap = target;
            cameraCell = IntVec3.Invalid;
            followed = null;
            LabHarness.LogEvent($"MAPUPDATE current map -> {target.uniqueID} ({mapIndex + 1}/{maps.Count})");
        }

        static void MoveCamera(float now)
        {
            Map map = Find.CurrentMap;
            CameraDriver camera = Find.CameraDriver;
            if (map == null || camera == null) return;
            if (cameraMapId != map.uniqueID) { cameraMapId = map.uniqueID; cameraCell = IntVec3.Invalid; camera.SetRootSize(view.Zoom); }
            // With nothing to follow, the camera wanders.
            if (view.Camera == CameraMode.Follow && TryFollow(map, camera, now)) return;
            if (view.Camera == CameraMode.Corner) { MoveToCorner(map, camera, now); return; }
            if (cameraCell.IsValid && now <= nextCameraMove) return;
            nextCameraMove = now + 5f + random.Next(0, 10);
            cameraCell = new IntVec3(random.Next(0, map.Size.x), 0, random.Next(0, map.Size.z));
            camera.JumpToCurrentMapLoc(cameraCell);
        }

        // Returns false when the map has nothing to follow.
        static bool TryFollow(Map map, CameraDriver camera, float now)
        {
            if (followed == null || !followed.Spawned || followed.Map != map || now > nextFollowPick)
            {
                nextFollowPick = now + 30f;
                followed = PickFollowTarget(map);
            }
            if (followed == null) return false;
            camera.JumpToCurrentMapLoc(followed.DrawPos);
            return true;
        }

        static void MoveToCorner(Map map, CameraDriver camera, float now)
        {
            if (cameraCell.IsValid && now <= nextCameraMove) return;
            nextCameraMove = now + 120f + random.Next(0, 120);
            int corner = random.Next(0, 4);
            int x = (corner & 1) == 0 ? map.Size.x * 12 / 100 : map.Size.x * 88 / 100;
            int z = (corner & 2) == 0 ? map.Size.z * 12 / 100 : map.Size.z * 88 / 100;
            cameraCell = new IntVec3(x, 0, z);
            camera.JumpToCurrentMapLoc(cameraCell);
        }

        static Thing PickFollowTarget(Map map)
        {
            // A vehicle (Vehicle Framework) first, then a free colonist.
            Pawn colonist = null;
            var pawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < pawns.Count; i++)
            {
                Pawn pawn = pawns[i];
                if (pawn == null || pawn.Destroyed) continue;
                if (pawn.Faction == Faction.OfPlayer && LabVehicles.Active && LabVehicles.IsVehicle(pawn)) return pawn;
                if (colonist == null && pawn.IsFreeColonist) colonist = pawn;
            }
            return colonist;
        }

        static void EmulateDrawReads()
        {
            Map map = Find.CurrentMap;
            if (map == null || Find.CameraDriver == null) return;
            CellRect viewRect = Find.CameraDriver.CurrentViewRect.ExpandedBy(1);
            viewPawns.Clear();
            var pawns = map.mapPawns.AllPawnsSpawned;
            for (int i = 0; i < pawns.Count && viewPawns.Count < 200; i++)
                if (pawns[i] != null && viewRect.Contains(pawns[i].Position)) viewPawns.Add(pawns[i]);
            for (int i = 0; i < viewPawns.Count; i++)
            {
                try { _ = viewPawns[i].DrawPos; emulatedReads++; }
                catch (Exception e)
                {
                    if (swallowed.Add("DrawPos:" + viewPawns[i].def.defName)) LabHarness.LogEvent($"MAPUPDATE DrawPos read failed for {viewPawns[i].def.defName}: {e.Message}");
                }
            }
            viewPawns.Clear();
        }

        static void LogState()
        {
            Map map = Find.CurrentMap;
            CameraDriver camera = Find.CameraDriver;
            string viewText = "-", position = "-";
            if (camera != null)
            {
                CellRect viewRect = camera.CurrentViewRect;
                viewText = $"{viewRect.minX},{viewRect.minZ}..{viewRect.maxX},{viewRect.maxZ}";
                position = camera.MapPosition.x + "," + camera.MapPosition.z;
            }
            LabHarness.LogEvent($"MAPUPDATE frames={frames} targetFps={Application.targetFrameRate} hitches={hitches} map={(map != null ? map.uniqueID : -1)} cam={view.Camera}@{position} view={viewText} screen={UI.screenWidth}x{UI.screenHeight} follow={followed?.LabelShort ?? "-"} drawReads={emulatedReads}");
            if (!viewLogged && map != null && camera != null)
            {
                viewLogged = true;
                CellRect viewRect = camera.CurrentViewRect;
                if (viewRect.Width <= 0 || viewRect.Height <= 0 || viewRect.Width > 2000) LabHarness.LogEvent("MAPUPDATE WARN camera view rect looks invalid in this mode: " + viewText);
            }
        }
    }
}
