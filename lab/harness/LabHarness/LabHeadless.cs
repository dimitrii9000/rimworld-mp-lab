// Patches that let a lab instance run headless (-batchmode -nographics), like the ArbiterPatches of Multiplayer.
// The harness applies them only when Unity runs in batch mode. Without -labmapupdate they skip Map.MapUpdate. With it,
// MapUpdate runs, and they skip only the calls in it that draw.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;

namespace MpLab
{
    public static class LabHeadless
    {
        // Batch mode can report a 0x0 screen. ScreenPost then sets this size, and ViewRectPost takes its aspect.
        const int ScreenWidthWithoutGraphics = 1024, ScreenHeightWithoutGraphics = 768;
        // With graphics, every view rect stays within this limit.
        const int MaxViewRectCoordinate = 100000;

        static GUISkin skin;
        static bool screenFixed;
        static readonly HashSet<string> swallowed = new HashSet<string>();

        public static void Apply(Harmony harmony, bool keepMapUpdate)
        {
            var self = typeof(LabHeadless);
            var mapUpdate = AccessTools.Method(typeof(Map), nameof(Map.MapUpdate));
            // A long event with a loading text normally waits until the game paints the loading window once.
            var queuedLongEvent = AccessTools.Inner(typeof(LongEventHandler), "QueuedLongEvent");
            harmony.Patch(AccessTools.PropertyGetter(queuedLongEvent, "ShouldWaitUntilDisplayed"), prefix: new HarmonyMethod(self, nameof(FalsePrefix)));
            harmony.Patch(AccessTools.PropertyGetter(typeof(GUI), nameof(GUI.skin)), prefix: new HarmonyMethod(self, nameof(SkinPrefix)));
            foreach (var method in new MethodBase[]
            {
                AccessTools.Method(typeof(WaterInfo), nameof(WaterInfo.SetTextures)),
                AccessTools.Method(typeof(SubcameraDriver), nameof(SubcameraDriver.UpdatePositions)),
                AccessTools.Method(typeof(Prefs), nameof(Prefs.Save)),
                AccessTools.Method(typeof(FloatMenuOption), nameof(FloatMenuOption.SetSizeMode)),
                AccessTools.Method(typeof(Section), nameof(Section.RegenerateAllLayers)),
                AccessTools.Method(typeof(Section), "RegenerateDirtyLayers"),
                AccessTools.Method(typeof(MapDrawLayer), "DrawLayer"),
                mapUpdate,
                AccessTools.Method(typeof(GUIStyle), nameof(GUIStyle.CalcSize)),
                AccessTools.Method(typeof(WorldGrid), "InitializeGlobalLayers"),
                AccessTools.Method(typeof(Targeter), nameof(Targeter.TargeterUpdate)),
                AccessTools.Method(typeof(Targeter), nameof(Targeter.TargeterOnGUI)),
            })
            {
                if (method == null) continue;
                if (keepMapUpdate && method == mapUpdate) continue;
                try { harmony.Patch(method, prefix: new HarmonyMethod(self, nameof(SkipPrefix)) { priority = Priority.First }); }
                catch (System.Exception e) { LabHarness.LogEvent("HEADLESS skip-patch failed " + method.DeclaringType?.Name + "." + method.Name + ": " + e.Message); }
            }
            var initializeLayer = AccessTools.Method(typeof(PlanetLayer), nameof(PlanetLayer.InitializeLayer));
            if (initializeLayer != null) harmony.Patch(initializeLayer, postfix: new HarmonyMethod(self, nameof(PlanetLayerPost)));
            var portraitGet = AccessTools.Method(typeof(PortraitsCache), nameof(PortraitsCache.Get));
            if (portraitGet != null) harmony.Patch(portraitGet, transpiler: new HarmonyMethod(self, nameof(IsCreatedTranspiler)));
            // Without graphics a terrain icon has no texture, and every GetGizmos call that reads it throws.
            var croppedTerrainTextureRect = AccessTools.Method(typeof(Widgets), nameof(Widgets.CroppedTerrainTextureRect));
            if (croppedTerrainTextureRect != null) harmony.Patch(croppedTerrainTextureRect, prefix: new HarmonyMethod(self, nameof(CropPrefix)));
            // Without graphics the radius ring of a selected building throws a NullReferenceException every frame and stops the rest of UIRootUpdate.
            var drawSelectionOverlays = AccessTools.Method(typeof(SelectionDrawer), nameof(SelectionDrawer.DrawSelectionOverlays));
            if (drawSelectionOverlays != null) harmony.Patch(drawSelectionOverlays, finalizer: new HarmonyMethod(self, nameof(SwallowFinalizer)));
            if (!keepMapUpdate) { LabHarness.LogEvent("HEADLESS patches applied"); return; }
            int drawStubs = ApplyMapUpdateStubs(harmony);
            LabHarness.LogEvent($"HEADLESS patches applied, map update kept, draw stubs={drawStubs}");
        }

        // The calls of MapUpdate that only draw.
        static readonly string[] DrawOnly =
        {
            "Verse.MapDrawer:MapMeshDrawerUpdate_First",
            "Verse.MapDrawer:DrawMapMesh",
            "Verse.DynamicDrawManager:DrawDynamicThings",
            "RimWorld.GameConditionManager:GameConditionManagerDraw",
            "Verse.MapEdgeClipDrawer:DrawClippers",
            "Verse.DesignationManager:DrawDesignations",
            "Verse.OverlayDrawer:DrawAllOverlays",
            "Verse.TemporaryThingDrawer:Draw",
            "Verse.FleckManager:FleckManagerDraw",
            "Verse.GlobalRendererUtility:UpdateGlobalShadersParams",
            "RimWorld.PlantFallColors:SetFallShaderGlobals",
        };

        // Updates that do not draw but touch materials or sound keep running. A failure in batch mode must not stop the
        // rest of MapUpdate, because MapComponentUpdate comes last.
        static readonly string[] Guarded =
        {
            "Verse.SkyManager:SkyManagerUpdate",
            "Verse.WeatherManager:WeatherManagerUpdate",
            "Verse.AI.Group.LordManager:LordManagerUpdate",
            // Not PostTickVisuals: Multiplayer also runs it inside the map tick, where a swallowed exception would hide a bug.
        };

        // Returns the number of draw stubs.
        static int ApplyMapUpdateStubs(Harmony harmony)
        {
            var self = typeof(LabHeadless);
            int drawStubs = 0;
            foreach (string name in DrawOnly)
            {
                var method = FindMethodOrLog(name, "draw stub");
                if (method == null) continue;
                try { harmony.Patch(method, prefix: new HarmonyMethod(self, nameof(SkipPrefix)) { priority = Priority.First }); drawStubs++; }
                catch (Exception e) { LabHarness.LogEvent("HEADLESS draw stub failed " + name + ": " + e.Message); }
            }
            foreach (string name in Guarded)
            {
                var method = FindMethodOrLog(name, "guard");
                if (method == null) continue;
                try { harmony.Patch(method, finalizer: new HarmonyMethod(self, nameof(SwallowFinalizer))); }
                catch (Exception e) { LabHarness.LogEvent("HEADLESS guard failed " + name + ": " + e.Message); }
            }
            var scale = AccessTools.Method(typeof(UI), nameof(UI.ApplyUIScale));
            if (scale != null) harmony.Patch(scale, postfix: new HarmonyMethod(self, nameof(ScreenPost)));
            // Without graphics the camera cannot project the screen corners, and the view rect comes out as int.MinValue.
            // ViewRectPost computes it from the camera root position and zoom.
            var currentViewRect = AccessTools.PropertyGetter(typeof(CameraDriver), nameof(CameraDriver.CurrentViewRect));
            if (currentViewRect != null) harmony.Patch(currentViewRect, postfix: new HarmonyMethod(self, nameof(ViewRectPost)));
            return drawStubs;
        }

        // Returns the method "Type:Method", or null with a log line when it is missing or ambiguous.
        static MethodInfo FindMethodOrLog(string name, string purpose)
        {
            MethodInfo method = null;
            // AccessTools.Method throws for an ambiguous name.
            try { method = AccessTools.Method(name); } catch (Exception) { }
            if (method == null) LabHarness.LogEvent($"HEADLESS {purpose} target missing: {name}");
            return method;
        }

        static Exception SwallowFinalizer(Exception __exception, MethodBase __originalMethod)
        {
            if (__exception == null) return null;
            string key = __originalMethod?.DeclaringType?.Name + "." + __originalMethod?.Name;
            if (swallowed.Add(key)) LabHarness.LogEvent($"HEADLESS swallowed exception in {key}: {__exception.GetType().Name}: {__exception.Message}");
            return null;
        }

        static readonly FieldInfo cameraRootPosition = AccessTools.Field(typeof(CameraDriver), "rootPos");
        static readonly FieldInfo cameraRootSize = AccessTools.Field(typeof(CameraDriver), "rootSize");

        static bool IsBoundedViewRect(CellRect rect) =>
            rect.minX > -MaxViewRectCoordinate && rect.Width > 0 && rect.Width < MaxViewRectCoordinate;

        static void ViewRectPost(CameraDriver __instance, ref CellRect __result)
        {
            if (IsBoundedViewRect(__result)) return;
            if (cameraRootPosition == null || cameraRootSize == null) return;
            var position = (Vector3)cameraRootPosition.GetValue(__instance);
            float size = (float)cameraRootSize.GetValue(__instance);
            int halfHeight = Mathf.CeilToInt(size), halfWidth = Mathf.CeilToInt(size * ScreenWidthWithoutGraphics / (float)ScreenHeightWithoutGraphics);
            int centerX = Mathf.RoundToInt(position.x), centerZ = Mathf.RoundToInt(position.z);
            __result = new CellRect(centerX - halfWidth, centerZ - halfHeight, halfWidth * 2 + 1, halfHeight * 2 + 1);
        }

        // The camera view rect needs a real aspect ratio.
        static void ScreenPost()
        {
            if (UI.screenWidth > 0 && UI.screenHeight > 0) return;
            UI.screenWidth = ScreenWidthWithoutGraphics;
            UI.screenHeight = ScreenHeightWithoutGraphics;
            if (!screenFixed) { screenFixed = true; LabHarness.LogEvent($"HEADLESS screen size was 0, using {ScreenWidthWithoutGraphics}x{ScreenHeightWithoutGraphics} for the view rect"); }
        }

        static bool CropPrefix(Texture2D tex, ref Rect __result)
        {
            if (tex != null) return true;
            __result = new Rect(0f, 0f, 1f, 1f);
            return false;
        }

        static bool FalsePrefix(ref bool __result) { __result = false; return false; }
        static bool SkipPrefix() => false;

        static bool SkinPrefix(ref GUISkin __result)
        {
            if (skin == null) skin = ScriptableObject.CreateInstance<GUISkin>();
            __result = skin;
            return false;
        }

        static void PlanetLayerPost(PlanetLayer __instance) => __instance.WorldDrawLayers?.Clear();

        static readonly MethodInfo renderTextureIsCreated = AccessTools.Method(typeof(RenderTexture), nameof(RenderTexture.IsCreated));

        // Without graphics a render texture is never created, so PortraitsCache.Get would create and render the portrait
        // on every call.
        static IEnumerable<CodeInstruction> IsCreatedTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            foreach (var instruction in instructions)
            {
                yield return instruction;
                if (instruction.operand as MethodInfo != renderTextureIsCreated) continue;
                yield return new CodeInstruction(OpCodes.Pop);
                yield return new CodeInstruction(OpCodes.Ldc_I4_1);
            }
        }
    }
}
