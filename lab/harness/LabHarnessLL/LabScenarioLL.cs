// Example scenario "lifelessonsplayeractions" for one optional mod (Life Lessons). Copy its structure for your own mods.
// The host does the player actions of the Life Lessons interface, through real gizmos and through the synced helpers of
// the sync-fix mod (<labsyncfixns>.LifeLessons.SyncedHelpers, see SyncFixModHooks). Without them the scenario logs
// "LLSCEN skipped: <reason>".
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using LifeLessons;
using RimWorld;
using Verse;
using Verse.AI.Group;

namespace MpLab
{
    public static class LabScenarioLL
    {
        const int SendIntervalTicks = 30, StateIntervalTicks = 2500, RejoinStateIntervalTicks = 250;
        const int CreatePlanTick = 300, ConfigurePlanTick = 900, AssignDeskTick = 2200, PioneeringTick = 2700, LeaveClassTick = 3200;
        const int ForceClassTick = 6000, NoClassTimeoutTick = 30000, RejoinOrderDelayTicks = 600;
        const int MaxStudents = 3, ScheduleDays = 15, ChairCount = 6, ChairSearchRadius = 9;

        enum Stage { CreatePlan, ConfigurePlan, AssignDesk, Pioneering, LeaveClass, RejoinClass, HostActionsDone }

        static Stage stage;
        static readonly Queue<(string, Action)> pending = new Queue<(string, Action)>();
        // The played tick of the last sent helper call. Null before the first call.
        static int? lastSentTick;
        // The student who leaves the class and the desk of that class. The host step sets them.
        static int? rejoinStudentId, rejoinDeskId;
        static int rejoinAt;
        static bool forceSent;

        // The sync-fix mod registers these helpers as Multiplayer sync methods, so a call on the host becomes a synced command.
        const string HelperType = "LifeLessons.SyncedHelpers";
        const int FlagInjured = 0; // SyncedHelpers flag index for LessonPlan.config.conveneIfInjured

        static void Enqueue(string what, Action action) => pending.Enqueue((what, action));

        static void Fail(string reason) => LabScenarios.Fail(LabScenarios.LifeLessonsPlayerActions, reason);

        static void InvokeSyncFixHelper(string name, params object[] arguments)
        {
            string relativeName = HelperType + ":" + name;
            var method = SyncFixModHooks.FindMethod(relativeName);
            if (method == null) throw new InvalidOperationException(SyncFixModHooks.DescribeMissing(relativeName));
            LabReflection.InvokeStatic(method, arguments);
        }

        public static void HostStep(Map map, int played)
        {
            if (pending.Count > 0) SendNextPending(played);
            else StepStage(map, played);
        }

        public static void ApplyTickPatches(Harmony harmony)
        {
            LabWorldTickLines.Add(harmony, "LLSTATE", StateIntervalTicks, BuildStateDigest);
            LabWorldTickLines.Add(harmony, "LLREJOIN", RejoinStateIntervalTicks, BuildClassStudentsDigest);
        }

        // One queued helper call per interval, so each becomes its own synced command.
        static void SendNextPending(int played)
        {
            if (lastSentTick.HasValue && played - lastSentTick.Value < SendIntervalTicks) return;
            var (what, action) = pending.Dequeue();
            lastSentTick = played;
            // A failed helper call skips only this action. The state digest then shows what is missing.
            try { action(); LabHarness.LogEvent("LLSCEN sent " + what); }
            catch (Exception e) { LabHarness.LogEvent("LLSCEN send failed " + what + ": " + e.Message); }
        }

        static void StepStage(Map map, int played)
        {
            switch (stage)
            {
                case Stage.CreatePlan: if (played >= CreatePlanTick) StepCreatePlan(); return;
                case Stage.ConfigurePlan: if (played >= ConfigurePlanTick) StepConfigurePlan(map); return;
                case Stage.AssignDesk: if (played >= AssignDeskTick) StepAssignDesk(map); return;
                case Stage.Pioneering: if (played >= PioneeringTick) StepPioneering(map); return;
                case Stage.LeaveClass: if (played >= LeaveClassTick) StepLeaveClass(map, played); return;
                case Stage.RejoinClass: if (played >= rejoinAt + RejoinOrderDelayTicks) StepRejoinClass(map); return;
                case Stage.HostActionsDone: return;
            }
        }

        static void StepCreatePlan()
        {
            if (SyncFixModHooks.FindType(HelperType) == null) { LabScenarios.Skip(LabScenarios.LifeLessonsPlayerActions, SyncFixModHooks.DescribeMissing(HelperType)); return; }
            Enqueue("CreatePlan", () => InvokeSyncFixHelper("CreatePlan"));
            Enqueue("CreateSchedule", () => InvokeSyncFixHelper("CreateSchedule"));
            LabHarness.LogEvent("LLSCEN create plan+schedule sent");
            stage = Stage.ConfigurePlan;
        }

        static bool CanLearn(Pawn pawn, ProficiencyDef proficiency) =>
            pawn.GetComp<ProficiencyComp>() is ProficiencyComp comp && !comp.CompletedProficiencies.Contains(proficiency) && comp.CanLearn(proficiency);

        static void StepConfigurePlan(Map map)
        {
            var data = Current.Game.GetComponent<LifeLessonsData>();
            var plan = data.lessonPlans.LastOrDefault();
            var schedule = data.schedules.LastOrDefault();
            if (plan == null || schedule == null) { Fail("plan/schedule not created"); return; }
            var colonists = map.mapPawns.FreeColonists.OrderBy(p => p.thingIDNumber).ToList();
            // Try the first colonists (lowest ids) first, because the kit colonists (high ids) do not convene a class.
            Pawn teacher = null;
            ProficiencyDef proficiency = null;
            foreach (var colonist in colonists)
            {
                var comp = colonist.GetComp<ProficiencyComp>();
                if (comp == null) continue;
                proficiency = comp.CompletedProficiencies.OrderBy(d => d.defName).FirstOrDefault(d => colonists.Any(other => other != colonist && CanLearn(other, d)));
                if (proficiency != null) { teacher = colonist; break; }
            }
            if (teacher == null) { Fail("no teachable proficiency"); return; }
            Enqueue("AddPlanProficiency", () => InvokeSyncFixHelper("AddPlanProficiency", plan, proficiency));
            Enqueue("SetPlanTeacher", () => InvokeSyncFixHelper("SetPlanTeacher", plan, teacher));
            foreach (var student in colonists.Where(c => c != teacher && CanLearn(c, proficiency)).Take(MaxStudents))
                Enqueue("AddPlanStudent", () => InvokeSyncFixHelper("AddPlanStudent", plan, student));
            for (int day = 0; day < ScheduleDays; day++)
            {
                int scheduleDay = day;
                Enqueue("SetScheduleDayAllHours", () => InvokeSyncFixHelper("SetScheduleDayAllHours", schedule, scheduleDay, plan, false));
            }
            Enqueue("SetPlanConfigFlag", () => InvokeSyncFixHelper("SetPlanConfigFlag", plan, FlagInjured, true));
            LabHarness.LogEvent($"LLSCEN plan configured teacher={teacher.LabelShort} prof={proficiency.defName} day={GenLocalDate.DayOfQuadrum(map)}");
            stage = Stage.AssignDesk;
        }

        static void StepAssignDesk(Map map)
        {
            var schedule = Current.Game.GetComponent<LifeLessonsData>().schedules.LastOrDefault();
            var desk = ListTeacherDesks(map).FirstOrDefault();
            if (desk == null) { Fail("no teacher desk on map"); return; }
            var command = desk.TryGetComp<TeachingManagerComp>().CompGetGizmosExtra().OfType<Command_Action>().FirstOrDefault();
            command?.action();
            var floatMenu = Find.WindowStack.Windows.OfType<FloatMenu>().FirstOrDefault();
            var options = floatMenu == null ? null : LabReflection.ReadFloatMenuOptions(floatMenu);
            var option = options?.FirstOrDefault(o => o.Label == schedule?.name);
            if (option == null) { floatMenu?.Close(false); Fail("schedule option not found"); return; }
            option.Chosen(false, floatMenu);
            floatMenu.Close(false);
            LabHarness.LogEvent($"LLSCEN desk {desk.def.defName}#{desk.thingIDNumber} assigned schedule via gizmo");
            // Students need chairs in the spectate area, else the class reports "no free seat". The kit area has no chairs.
            var center = IntVec3.FromVector3(desk.TrueCenter());
            var cells = Util.GetOffsetCells(center, desk.Rotation, ChairSearchRadius).ClipInsideMap(map).Cells
                .Where(c => c.Standable(map) && c.GetEdifice(map) == null && c.GetFirstItem(map) == null && !c.Fogged(map) && map.reachability.CanReachColony(c))
                .OrderBy(c => c.DistanceToSquared(center)).ThenBy(c => c.x).ThenBy(c => c.z).Take(ChairCount).ToList();
            foreach (var cell in cells)
                Enqueue("SpawnChair", () => LabSyncHelpers.SyncedSpawnBuilding(map, "DiningChair", "WoodLog", cell.x, cell.z, desk.Rotation.Opposite.AsInt));
            LabHarness.LogEvent($"LLSCEN chairs queued: {cells.Count}");
            stage = Stage.Pioneering;
        }

        // Sets the pioneering proficiency through the synced method, as PioneeringWindow does.
        static void StepPioneering(Map map)
        {
            var pawn = map.mapPawns.FreeColonists.OrderBy(x => x.thingIDNumber).First();
            var comp = pawn.GetComp<ProficiencyComp>();
            var target = DefDatabase<ProficiencyDef>.AllDefsListForReading.OrderBy(d => d.defName).FirstOrDefault(d => CanLearn(pawn, d));
            if (comp?.Pioneering != null && target != null)
            {
                comp.Pioneering.SetPioneeringProficiency(target);
                LabHarness.LogEvent($"LLSCEN pioneering {pawn.LabelShort} -> {target.defName}");
            }
            stage = Stage.LeaveClass;
        }

        // Back-to-class test: a student leaves an active class, then gets the right-click order "rejoin class".
        static void StepLeaveClass(Map map, int played)
        {
            foreach (var desk in ListTeacherDesks(map))
            {
                var lord = desk.TryGetComp<TeachingManagerComp>().ActiveClass;
                if (!(lord?.LordJob is LordJob_AttendClass attendClass)) continue;
                var student = lord.ownedPawns.Where(p => p != attendClass.lessonPlan.teacher && attendClass.lessonPlan.Students.Contains(p)).OrderBy(p => p.thingIDNumber).FirstOrDefault();
                if (student == null) continue;
                var leave = attendClass.GetPawnGizmos(student).OfType<Command_Action>().FirstOrDefault();
                if (leave == null) continue;
                leave.action();
                rejoinStudentId = student.thingIDNumber; rejoinDeskId = desk.thingIDNumber; rejoinAt = played;
                LabHarness.LogEvent($"LLSCEN rejoin: {student.LabelShort}#{student.thingIDNumber} leaves class at desk#{desk.thingIDNumber}");
                stage = Stage.RejoinClass;
                return;
            }
            if (played >= ForceClassTick && !forceSent)
            {
                forceSent = true;
                LabHarness.LogEvent("LLSCEN no class yet: forcing one (synced, same code as TeachingManagerComp.CompTick)");
                LabSyncHelpers.SyncedInvoke(map, typeof(LabScenarioLL).FullName + ":" + nameof(ForceClass));
            }
            if (played > NoClassTimeoutTick) Fail("rejoin: no active class with students");
        }

        static void StepRejoinClass(Map map)
        {
            stage = Stage.HostActionsDone;
            var student = map.mapPawns.FreeColonistsSpawned.FirstOrDefault(p => p.thingIDNumber == rejoinStudentId);
            var desk = map.listerThings.AllThings.FirstOrDefault(x => x.thingIDNumber == rejoinDeskId);
            if (student == null || desk == null) { Fail("rejoin: student or desk gone"); return; }
            var workGiver = DefDatabase<WorkGiverDef>.GetNamed("LLRejoinClass");
            var options = FloatMenuMakerMap.GetOptions(new List<Pawn> { student }, desk.DrawPos, out _);
            bool LabelHas(string label, string part) => !part.NullOrEmpty() && label.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
            var option = options.FirstOrDefault(o => o.Label != null && (LabelHas(o.Label, workGiver.gerund) || LabelHas(o.Label, workGiver.verb) || LabelHas(o.Label, workGiver.label)));
            LabHarness.LogEvent($"LLSCEN rejoin menu: {string.Join(" / ", options.Select(o => o.Label + (o.Disabled ? "(off)" : "")))}");
            if (option == null || option.Disabled) { Fail("rejoin option not found"); return; }
            option.Chosen(true, null);
            LabHarness.LogEvent($"LLSCEN rejoin ordered for {student.LabelShort}#{student.thingIDNumber}");
        }

        /// <summary>Runs inside a synced command on every peer: starts the scheduled class like TeachingManagerComp.CompTick does.</summary>
        public static void ForceClass(Map map)
        {
            var data = Current.Game.GetComponent<LifeLessonsData>();
            var plan = data.lessonPlans.LastOrDefault();
            var desk = ListTeacherDesks(map).FirstOrDefault(x => x.TryGetComp<TeachingManagerComp>().Schedule != null);
            var comp = desk?.TryGetComp<TeachingManagerComp>();
            if (plan == null || comp == null || comp.ActiveClass != null || ((Building)desk).GetLord() != null) { LabHarness.LogEvent("LLSCEN force skipped"); return; }
            var isPawnAvailable = AccessTools.Method(typeof(TeachingManagerComp), "IsPawnAvailable");
            var shouldStudentAttend = AccessTools.Method(typeof(TeachingManagerComp), "ShouldStudentAttend");
            var attendees = plan.Students.Where(p =>
                (bool)isPawnAvailable.Invoke(comp, new object[] { p, null, plan }) && (bool)shouldStudentAttend.Invoke(comp, new object[] { p, plan, null })).ToList();
            if (attendees.Count == 0) { LabHarness.LogEvent("LLSCEN force skipped: no student can attend"); return; }
            attendees.Add(plan.teacher);
            int durationTicks = (int)AccessTools.Method(typeof(TeachingManagerComp), "GetLessonDurationTicks").Invoke(comp, new object[] { plan });
            var lord = LordMaker.MakeNewLord(Faction.OfPlayer, new LordJob_AttendClass(durationTicks, (Building)desk, plan), map, attendees);
            Traverse.Create(comp).Field("activeClass").SetValue(lord);
            lord.AddBuilding((Building)desk);
            LabHarness.LogEvent($"LLSCEN forced class lord#{lord.loadID} pawns={string.Join(",", attendees.Select(p => p.thingIDNumber))} ticks={durationTicks}");
        }

        static IEnumerable<Pawn> ListPlanStudents(LifeLessonsData data) =>
            data.lessonPlans.SelectMany(plan => plan.Students).Distinct().OrderBy(student => student.thingIDNumber);

        static string DescribeStudentInClass(Pawn student) =>
            $"student#{student.thingIDNumber} lord={(student.GetLord()?.LordJob is LordJob_AttendClass)} job={student.CurJobDef?.defName} duty={student.mindState?.duty?.def?.defName}";

        static IEnumerable<Thing> ListTeacherDesks(Map map) =>
            map.listerThings.AllThings.Where(x => x.TryGetComp<TeachingManagerComp>() != null).OrderBy(x => x.thingIDNumber);

        static bool IsAnyClassRunning(Map map) => ListTeacherDesks(map).Any(desk => desk.TryGetComp<TeachingManagerComp>().ActiveClass != null);

        // Returns the class state of every plan student while a class runs, else null.
        static string BuildClassStudentsDigest()
        {
            var map = LabHarness.HomeMap;
            if (map == null || !IsAnyClassRunning(map)) return null;
            return string.Join(" | ", ListPlanStudents(Current.Game.GetComponent<LifeLessonsData>()).Select(DescribeStudentInClass));
        }

        static string BuildStateDigest()
        {
            var map = LabHarness.HomeMap;
            if (map == null) return null;
            var digest = new StringBuilder();
            var data = Current.Game.GetComponent<LifeLessonsData>();
            digest.Append($"plans={data.lessonPlans.Count} schedules={data.schedules.Count}");
            foreach (var plan in data.lessonPlans)
                digest.Append($" | plan#{plan.id} '{plan.planName}' profs={string.Join(",", plan.Proficiencies.Select(d => d.defName))} teacher={plan.teacher?.thingIDNumber} students={string.Join(",", plan.Students.Select(s => s.thingIDNumber))} injured={plan.config?.conveneIfInjured}");
            foreach (var schedule in data.schedules)
                digest.Append($" | sched#{schedule.id} '{schedule.name}' cells={CountFilledHours(schedule)}");
            foreach (var desk in ListTeacherDesks(map))
            {
                var comp = desk.TryGetComp<TeachingManagerComp>();
                digest.Append($" | desk#{desk.thingIDNumber} sched={comp.Schedule?.name} class={(comp.ActiveClass != null)}");
            }
            digest.Append($" | studentXP={SumStudentExperience(data):F2}");
            var pioneering = map.mapPawns.FreeColonists.OrderBy(x => x.thingIDNumber).Select(x => x.GetComp<ProficiencyComp>()?.Pioneering?.proficiency?.defName).Where(x => x != null);
            digest.Append($" | pioneering={string.Join(",", pioneering)}");
            return digest.ToString();
        }

        // Returns the number of schedule hours that hold a lesson plan.
        static int CountFilledHours(ClassSchedule schedule)
        {
            int filled = 0;
            for (int day = 0; day < schedule.Count; day++)
                for (int hour = 0; hour < schedule[day].Count; hour++)
                    if (schedule[day][hour] != null) filled++;
            return filled;
        }

        static float SumStudentExperience(LifeLessonsData data)
        {
            float experience = 0;
            foreach (var plan in data.lessonPlans)
                foreach (var student in plan.Students)
                    experience += SumExperience(student, plan.Proficiencies);
            return experience;
        }

        // Returns the practical and theoretical experience of the student in these proficiencies.
        static float SumExperience(Pawn student, IEnumerable<ProficiencyDef> proficiencies)
        {
            float experience = 0;
            foreach (var proficiency in proficiencies)
            {
                var record = student.GetComp<ProficiencyComp>()?.TryGetProficiency(proficiency);
                if (record != null) experience += record.PracticalXpEarned + record.TheoreticalXpEarned;
            }
            return experience;
        }
    }
}
