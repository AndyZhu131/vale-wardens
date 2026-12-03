using System;
using System.IO;
using UnityEngine;

namespace ValeWardens
{
    public sealed class VillageBoard : MonoBehaviour
    {
        private const int DefaultSeed = 4, CanvasWidth = 1280, CanvasHeight = 800;
        private const float TileWidth = 60, TileHeight = 55;
        private const int LogPage = 5;
        private static readonly Vector2 BoardOrigin = new Vector2(34, 146);
        private static readonly Color Ink = Tint(0xF3EBD8);
        private static readonly Color Muted = Tint(0xB6C4B8);
        private static readonly Color Gold = Tint(0xF4CE81);
        private static readonly Color Dark = Tint(0x131E23);
        private static readonly Color Panel = Tint(0x202F31);
        private static readonly Color Border = Tint(0x425552);
        private static readonly Color Water = Tint(0x245667);
        private static readonly Color Foam = Tint(0x76C2CA);
        private static readonly Color[] Coats = { Tint(0xF6B76C), Tint(0xEF8A86), Tint(0xB8D997) };

        private VillageClock clock;
        private Cell aim;
        private int logOffset;
        private string feedback, checkpointNotice;
        private Texture2D circle, triangle;
        private GUIStyle title, label, small, card, logStyle, logTick, button;
        private Vector2 oldGuardian, settledGuardian;
        private readonly Vector2[] oldPeople = new Vector2[3];
        private readonly Vector2[] settledPeople = new Vector2[3];
        private float motion = 1f, waterTime;
        private VillageWorld World => clock.World;

        private void Awake()
        {
            Application.targetFrameRate = 60;
            var args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "-valeSeed");
            int seed = index >= 0 && index + 1 < args.Length && int.TryParse(args[index + 1], out int found)
                ? found : DefaultSeed;
            int layoutArg = Array.IndexOf(args, "-valeLayout");
            var layout = layoutArg >= 0 && layoutArg + 1 < args.Length ? VillageLayout.Find(args[layoutArg + 1]) : null;
            if (layoutArg >= 0 && layout == null) Debug.LogWarning("Unknown -valeLayout. Using Mistbell Vale.");
            UseWorld(new VillageWorld(seed, layout ?? VillageLayout.Mistbell));
        }

        private void Start()
        {
            if (!Array.Exists(Environment.GetCommandLineArgs(), arg => arg == "-valeSmoke")) return;
            try
            {
                var mistbell = VillageLayout.Mistbell;
                RunSmoke(mistbell, 7, -1, -1, mistbell.Landing, Ending.Evacuated, 2, 2);
                RunSmoke(mistbell, 4, 3, -1, mistbell.Landing, Ending.Victory, 3, 2);
                RunSmoke(mistbell, 7, -1, 9, mistbell.Landing, Ending.Victory, 3, 2);
                RunSmoke(mistbell, 7, 9, -1, new Cell(1, 1), Ending.Lost, 1, 0);
                RunSmoke(VillageLayout.Forkwater, 4, -1, -1, VillageLayout.Forkwater.Landing, Ending.Victory, 3, 2);
                RunSmoke(VillageLayout.Stonecut, 4, -1, 9, VillageLayout.Stonecut.Landing, Ending.Evacuated, 2, 2);
                RunSmoke(VillageLayout.Stonecut, 4, -1, 22, VillageLayout.Stonecut.Landing, Ending.Victory, 3, 2);
                RunSmoke(mistbell, 4, -1, -1, mistbell.Landing, Ending.Victory, 3, 2, relationships: true);
                Debug.Log("VALE_SMOKE PASS: scene boot, physical outcomes, pending orders and reciprocal evidence");
                Application.Quit(0);
            }
            catch (Exception error)
            {
                Debug.LogException(error);
                Application.Quit(1);
            }
        }

        private void RunSmoke(VillageLayout layout, int seed, int ring, int brace, Cell target,
            Ending expected, int expectedSafe, int expectedGrain, bool relationships = false)
        {
            UseWorld(new VillageWorld(seed, layout, null, hasRelationships: relationships));
            aim = target;
            while (World.Ending == Ending.InProgress)
            {
                if (World.Tick == ring) Send(Intervention.Ring);
                if (World.Tick == brace) Send(Intervention.Brace);
                if (World.OrderPending || (relationships && World.Tick == 25))
                {
                    using (var checkpoint = new StringWriter())
                    {
                        VillageCheckpoint.Write(checkpoint, World);
                        using (var reader = new StringReader(checkpoint.ToString()))
                            UseWorld(VillageCheckpoint.Read(reader));
                    }
                }
                Step();
            }
            if (World.Ending != expected || World.SafeCount != expectedSafe || World.Grain != expectedGrain)
                throw new InvalidOperationException($"Expected {expected}, {expectedSafe}, {expectedGrain}. " +
                    $"Got {World.Ending}, {World.SafeCount}, {World.Grain}.");
            if (relationships && (!World.Residents[1].AssistedGraywing ||
                World.Residents[1].TrustInGraywing != VillageWorld.MaxRelationship))
                throw new InvalidOperationException("Expected Fen to remember the rescue and assist Graywing.");
            Debug.Log($"VALE_SMOKE {layout.Id} {expected} tick={World.Tick} safe={World.SafeCount} grain={World.Grain}");
        }

        private void UseWorld(VillageWorld world)
        {
            clock = new VillageClock(world);
            aim = World.Layout.Landing;
            checkpointNotice = null;
            feedback = "Actions settle on the next beat.";
            logOffset = 0;
            motion = 1f;
            waterTime = 0f;
            oldGuardian = settledGuardian = Center(World.Guardian);
            for (int i = 0; i < World.Residents.Count; i++)
                oldPeople[i] = settledPeople[i] = PersonPosition(i);
        }

        private void Update()
        {
            float delta = Time.unscaledDeltaTime;
            if (clock.Playing) waterTime += delta * clock.Speed;
            motion = Mathf.Min(1f, motion + delta * (clock.Speed == 2 ? 5f : 3f));
            if (!clock.Playing) return;
            int before = World.Tick;
            clock.Update(delta);
            if (World.Tick != before) SettleMotion();
        }

        private void Step()
        {
            if (clock.Step()) SettleMotion();
        }

        private void SettleMotion()
        {
            oldGuardian = ActorPosition(oldGuardian, settledGuardian);
            settledGuardian = Center(World.Guardian);
            for (int i = 0; i < World.Residents.Count; i++)
            {
                oldPeople[i] = ActorPosition(oldPeople[i], settledPeople[i]);
                settledPeople[i] = PersonPosition(i);
            }
            motion = 0f;
        }

        private Vector2 ActorPosition(Vector2 before, Vector2 after) =>
            Vector2.Lerp(before, after, Mathf.SmoothStep(0f, 1f, motion));

        private Vector2 PersonPosition(int index)
        {
            return Center(World.Residents[index].Position) + new Vector2((index - 1) * 13f, 8f);
        }

        private void Send(Intervention kind)
        {
            checkpointNotice = null;
            var target = kind == Intervention.Ring ? aim : World.Layout.Sluice;
            var result = World.Request(World.NextOrderId(), World.Tick, kind, target);
            feedback = result == OrderResult.Queued
                ? (kind == Intervention.Ring ? "Bell queued. Advance one beat to ring." : "Board queued. Advance one beat to place it.")
                : result == OrderResult.Illegal ? "Choose a land tile that Graywing can reach."
                : result == OrderResult.Busy ? "Advance one beat to settle the queued action."
                : result == OrderResult.Spent ? "The oak board has already been used."
                : "This watch has ended.";
        }

        private void TogglePlay()
        {
            if (clock.Playing) clock.Pause();
            else clock.Play();
        }

        private void OnGUI()
        {
            PrepareStyles();
            if (Event.current.type == EventType.Repaint)
                Fill(new Rect(0, 0, Screen.width, Screen.height), Dark);
            float scale = Mathf.Min(Screen.width / (float)CanvasWidth, Screen.height / (float)CanvasHeight);
            if (scale <= 0) return;
            var original = GUI.matrix;
            var offset = new Vector3((Screen.width - CanvasWidth * scale) / 2,
                (Screen.height - CanvasHeight * scale) / 2, 0);
            GUI.matrix = Matrix4x4.TRS(offset, Quaternion.identity, new Vector3(scale, scale, 1));
            try
            {
                ReadKeys();
                DrawHeader();
                DrawVillage();
                DrawControls();
                DrawSidebar();
            }
            finally
            {
                GUI.matrix = original;
            }
        }

        private void ReadKeys()
        {
            var input = Event.current;
            if (input.type != EventType.KeyDown) return;
            if (input.control && (input.keyCode == KeyCode.S || input.keyCode == KeyCode.L))
            {
                Checkpoint(input.keyCode == KeyCode.L);
                input.Use();
                return;
            }
            switch (input.keyCode)
            {
                case KeyCode.Space: TogglePlay(); break;
                case KeyCode.RightArrow: Step(); break;
                case KeyCode.F: clock.ToggleSpeed(); break;
                case KeyCode.R: Send(Intervention.Ring); break;
                case KeyCode.B: Send(Intervention.Brace); break;
                case KeyCode.Alpha1: aim = World.Layout.Landing; break;
                case KeyCode.Alpha2: aim = World.Layout.Bridge; break;
                case KeyCode.M: NextLayout(); break;
                default: return;
            }
            input.Use();
        }

        private void Checkpoint(bool load)
        {
            string directory = Application.persistentDataPath;
            try
            {
                if (load)
                    UseWorld(VillageCheckpoint.LoadLatest(directory));
                else
                    VillageCheckpoint.Save(Path.Combine(directory, VillageCheckpoint.CurrentFileName), World);
                checkpointNotice = load
                    ? (World.HasRelationships ? "Loaded the local watch. Time is held." : "Loaded with classic rules. Time is held.")
                    : "Saved the current watch locally.";
            }
            catch (Exception error) when (error is IOException || error is InvalidDataException ||
                error is UnauthorizedAccessException)
            {
                checkpointNotice = load ? "Could not load the watch. Current play was kept."
                    : "Could not write the local checkpoint.";
                Debug.LogWarning($"Flood Watch checkpoint: {error.GetType().Name}");
            }
        }

        private void NextLayout()
        {
            for (int index = 0; index < VillageLayout.All.Count; index++)
            {
                if (VillageLayout.All[index] != World.Layout) continue;
                var next = VillageLayout.All[(index + 1) % VillageLayout.All.Count];
                UseWorld(new VillageWorld(World.Seed, next));
                return;
            }
        }

        private void DrawHeader()
        {
            Fill(new Rect(34, 24, 48, 3), Gold);
            Text(new Rect(34, 33, 420, 44), "Vale Wardens", title);
            Text(new Rect(36, 81, 495, 23), $"{World.Layout.Name.ToUpperInvariant()}  /  THE FLOOD WATCH", small);
            Text(new Rect(537, 30, 707, 27), "Bring all three villagers to the abbey with two sacks of grain.", label);
            Text(new Rect(537, 65, 707, 27), "Watch the river. Spend your one oak board when the crossing needs it.", small);
            Fill(new Rect(34, 112, 1210, 1), Border);
            Text(new Rect(34, 117, 550, 23), $"BEAT  {World.Tick:00} / {VillageWorld.Deadline}     {Phase()}", small);
            Text(new Rect(584, 117, 230, 23), clock.Playing ? "TIME RUNNING" : "TIME HELD", small);
        }

        private string Phase()
        {
            if (World.Ending != Ending.InProgress) return "WATCH ENDED";
            switch (World.Phase)
            {
                case FloodPhase.Rising: return "RISING WATER";
                case FloodPhase.FirstSurge: return "FIRST SURGE";
                case FloodPhase.Recession: return "RECESSION";
                case FloodPhase.Crest: return "CREST";
                case FloodPhase.Runoff: return "RUNOFF";
                default: return "LOW WATER";
            }
        }

        private void DrawVillage()
        {
            var bounds = new Rect(BoardOrigin.x, BoardOrigin.y, VillageWorld.Width * TileWidth, VillageWorld.Height * TileHeight);
            Fill(new Rect(bounds.x - 2, bounds.y - 2, bounds.width + 4, bounds.height + 4), Border);
            for (int y = 0; y < VillageWorld.Height; y++)
            for (int x = 0; x < VillageWorld.Width; x++)
                DrawTile(new Cell(x, y));

            if (World.BraceActive && World.Layout.ReliefApproaches.Count == 0)
            {
                var mouth = Center(World.Layout.Sluice) + new Vector2(-5, 15);
                Line(mouth, mouth + new Vector2(-116, 7), 8, Water);
                Line(mouth + new Vector2(-8, -1), mouth + new Vector2(-108, 5), 2, Foam);
            }
            DrawLandmarks();
            DrawSelection(aim, Gold);
            if (World.Cue.HasValue && !World.Cue.Value.Equals(aim)) DrawSelection(World.Cue.Value, Foam);
            for (int i = 0; i < World.Residents.Count; i++)
            {
                var resident = World.Residents[i];
                if (resident.State != ResidentState.Carried && resident.State != ResidentState.Missing)
                    DrawPerson(ActorPosition(oldPeople[i], PersonPosition(i)), Coats[i], resident.Grain,
                        resident.State == ResidentState.Stranded);
            }
            DrawGuardian(ActorPosition(oldGuardian, Center(World.Guardian)));
            if (Event.current.type == EventType.MouseDown && Event.current.button == 0 &&
                bounds.Contains(Event.current.mousePosition))
            {
                Vector2 relative = Event.current.mousePosition - BoardOrigin;
                var tile = new Cell((int)(relative.x / TileWidth), (int)(relative.y / TileHeight));
                if (World.Terrain(tile) != '#' && World.Terrain(tile) != '~')
                    aim = tile;
                Event.current.Use();
            }
        }

        private void DrawTile(Cell cell)
        {
            var box = Tile(cell);
            var center = box.center;
            char terrain = World.Terrain(cell);
            int depth = World.Depth(cell);
            int pattern = (cell.X * 197 + cell.Y * 719) % 7;
            bool crossing = terrain == 'B' || terrain == 'H' || terrain == 'F';
            Color grass = terrain == 'l' || terrain == 'M' || terrain == 'D' ? Tint(0x657254) : Tint(0x4F7156);
            if (terrain == 'r') grass = Tint(0x557969);
            if (cell.Y < 3) grass = Tint(0x658460);
            if (terrain == '#') grass = Tint(0x314B44);
            Fill(box, terrain == '~' ? Water : Color.Lerp(grass, Panel, pattern * 0.035f));
            if (terrain == '#' && cell.Y != VillageWorld.Height - 1)
            {
                Tree(center + new Vector2(-12, 3), 1.0f);
                Tree(center + new Vector2(10, 6), 0.75f);
            }
            else if (terrain != '~' && !crossing)
            {
                Fill(new Rect(box.x + 2, box.y + 2, box.width - 4, 1), Tint(0xFFFFFF, .10f));
                Line(center + new Vector2(-23, 13), center + new Vector2(-16, 8), 2, Tint(0xACBD7C, .35f));
                Line(center + new Vector2(16, -14), center + new Vector2(21, -17), 2, Tint(0xACBD7C, .32f));
            }

            if (crossing)
            {
                Fill(box, Water);
                Fill(new Rect(center.x - 21, box.y, 42, box.height), Tint(0x3A3027));
                for (int i = 0; i < 7; i++)
                    Fill(new Rect(center.x - 18, box.y + 2 + i * 7, 36, 5),
                        terrain == 'B' ? Tint(i % 2 == 0 ? 0xB48B59 : 0x9C754D) : Tint(i % 2 == 0 ? 0x92948A : 0x777C73));
            }
            if (terrain == '~' || depth > 0)
            {
                if (terrain != '~') Fill(box, Tint(0x22667E, depth == 1 ? .57f : .78f));
                for (int i = 0; i < 3; i++)
                {
                    float trail = Mathf.Repeat(waterTime * (8 + World.Stage * 2) + pattern * 6 + i * 11, 36);
                    Fill(new Rect(box.x + 4 + trail, box.y + 9 + i * 16, i == 1 ? 13 : 8, 1.5f),
                        Tint(0x88D4D3, i == 1 ? .60f : .31f));
                }
                if (crossing) Text(new Rect(box.x + 7, box.y + 19, 52, 18), "CLOSED", logTick);
            }
        }

        private void DrawLandmarks()
        {
            var tower = Center(World.Layout.Tower);
            Building(tower, Tint(0xCCD0BE), Tint(0x526677), 23, 34);
            Line(tower + new Vector2(0, -40), tower + new Vector2(0, -50), 2, Gold);
            Tag(tower + new Vector2(-30, 22), "Bell tower");

            var shelter = Center(World.Layout.Shelter);
            Building(shelter, Tint(0xE1DABF), Tint(0x804D48), 36, 23);
            Line(shelter + new Vector2(20, -4), shelter + new Vector2(20, -39), 2, Gold);
            Line(shelter + new Vector2(20, -35), shelter + new Vector2(34, -35), 5, Gold);
            Tag(shelter + new Vector2(-29, 23), "Abbey");

            var mill = Center(World.Layout.Mill);
            Building(mill, Tint(0xCEAE7E), Tint(0x824F42), 33, 21);
            var wheel = mill + new Vector2(15, 9);
            Disc(wheel, 11, Tint(0x4E3F32));
            float angle = World.Stage > 0 ? waterTime * 2 : 0;
            for (int i = 0; i < 3; i++)
            {
                var spoke = new Vector2(Mathf.Cos(angle + i * Mathf.PI / 3), Mathf.Sin(angle + i * Mathf.PI / 3)) * 8;
                Line(wheel - spoke, wheel + spoke, 2, Gold);
            }
            Disc(wheel, 3, Dark);
            Tag(mill + new Vector2(-29, 23), "Watermill");

            var sluice = Center(World.Layout.Sluice);
            Fill(new Rect(sluice.x - 16, sluice.y - 7, 32, 15), Tint(0x5E5544));
            Line(sluice + new Vector2(-21, -10), sluice + new Vector2(21, -10), 4, Gold);
            if (World.BraceActive) Line(sluice + new Vector2(-11, 3), sluice + new Vector2(11, -8), 7, Gold);
            if (!World.BraceSpent)
            {
                var rack = Center(World.Layout.PlankRack);
                Line(rack + new Vector2(-10, 5), rack + new Vector2(11, -6), 6, Gold);
            }
            Tag(sluice + new Vector2(-22, 19), "Sluice");

            var dock = Center(World.Layout.Landing);
            for (int i = 0; i < 4; i++)
                Fill(new Rect(dock.x - 13, dock.y - 11 + i * 5, 26, 3), Tint(0xB48758));
            Tag(dock + new Vector2(-24, 23), "Landing");
        }

        private void DrawPerson(Vector2 point, Color coat, int grain, bool stranded)
        {
            Disc(point + new Vector2(1, 7), 8, Tint(0x132022, .5f));
            Fill(new Rect(point.x - 4, point.y - 1, 8, 10), coat);
            Disc(point + new Vector2(0, -5), 4, Tint(0xF2D7AB));
            if (grain > 0) Disc(point + new Vector2(6, 3), 4, Gold);
            if (stranded)
            {
                Line(point - new Vector2(0, 20), point - new Vector2(0, 14), 2, Gold);
                Disc(point - new Vector2(0, 11), 1.5f, Gold);
            }
        }

        private void DrawGuardian(Vector2 point)
        {
            var body = point - new Vector2(0, 6);
            Disc(point + new Vector2(0, 10), 18, Tint(0x111D23, .66f));
            for (int direction = -1; direction <= 1; direction += 2)
            {
                var wing = body + new Vector2(11 * direction, -8);
                Shape(triangle, new Rect(wing.x - 14, wing.y - 12, 28, 21), Tint(0xA6AFD2));
                Line(body, wing + new Vector2(13 * direction, -4), 3, Tint(0xDBE1F4));
            }
            Disc(body, 11, Tint(0x424E76));
            Disc(body + new Vector2(-4, -3), 2, Gold);
            Disc(body + new Vector2(4, -3), 2, Gold);
            if (World.Carrying >= 0) DrawPerson(point + new Vector2(9, 19), Coats[World.Carrying], 0, false);
        }

        private void DrawSelection(Cell cell, Color color)
        {
            var r = Tile(cell);
            Fill(new Rect(r.x + 2, r.y + 2, r.width - 4, 2), color);
            Fill(new Rect(r.x + 2, r.yMax - 4, r.width - 4, 2), color);
            Fill(new Rect(r.x + 2, r.y + 2, 2, r.height - 4), color);
            Fill(new Rect(r.xMax - 4, r.y + 2, 2, r.height - 4), color);
        }

        private void DrawControls()
        {
            if (Control(new Rect(34, 664, 114, 43), clock.Playing ? "Pause" : "Play", World.Ending == Ending.InProgress))
                TogglePlay();
            if (Control(new Rect(156, 664, 74, 43), "Step", World.Ending == Ending.InProgress)) Step();
            if (Control(new Rect(238, 664, 68, 43), clock.Speed + "x", World.Ending == Ending.InProgress)) clock.ToggleSpeed();
            bool canOrder = !World.OrderPending && World.Ending == Ending.InProgress;
            if (Control(new Rect(327, 664, 166, 43), "Ring here  [R]", canOrder)) Send(Intervention.Ring);
            if (Control(new Rect(501, 664, 182, 43), "Brace sluice  [B]", canOrder && !World.BraceSpent)) Send(Intervention.Brace);
            if (Control(new Rect(711, 664, 103, 43), "Restart"))
                UseWorld(new VillageWorld(World.Seed, World.Layout, null, World.HasRelationships));
            string receipt = checkpointNotice ?? (World.OrderPending ? feedback
                : $"Aimed at {Place(aim)}. Unmilled stock: {World.MillStock}. Seed: {World.Seed}.");
            Text(new Rect(34, 721, 780, 23), receipt, label);
            Text(new Rect(34, 750, 780, 23), "Space play/pause  ·  → step  ·  F speed  ·  M next map  ·  Ctrl+S save  ·  Ctrl+L load", small);
        }

        private void DrawSidebar()
        {
            const float x = 839, width = 405;
            Box(new Rect(x, 146, width, 116));
            string status = World.Ending == Ending.InProgress ? "The watch" :
                World.Ending == Ending.Victory ? "Village secured" :
                World.Ending == Ending.Evacuated ? "Partial evacuation" : "Village lost";
            Text(new Rect(x + 15, 155, 377, 31), status, card);
            Text(new Rect(x + 15, 191, 377, 22),
                $"{World.SafeCount}/{World.Residents.Count} sheltered       {World.Grain}/{VillageWorld.GrainNeeded} grain in abbey", label);
            string primary = VillageLayout.CrossingName(World.Terrain(World.Layout.Bridge));
            Text(new Rect(x + 15, 221, 377, 22), $"River {World.Stage}/4  ·  {primary} {(World.Depth(World.Layout.Bridge) == 0 ? "open" : "closed")}  ·  "
                + (World.BraceActive ? "diverting" : World.BraceSpent ? "board spent" : "board ready"), small);

            Box(new Rect(x, 271, width, 121));
            Text(new Rect(x + 15, 277, 375, 24), $"GRAYWING  /  {IntentText(World.GuardianIntent)}  " +
                $"·  {World.Stamina}/{VillageWorld.MaxStamina}  ·  injuries {World.Injury}", small);
            for (int i = 0; i < World.Residents.Count; i++)
            {
                var resident = World.Residents[i];
                Disc(new Vector2(x + 22, 319 + i * 23), 4, Coats[i]);
                string state = resident.State == ResidentState.HeadingOut ? "evacuating" : resident.State.ToString().ToLowerInvariant();
                Text(new Rect(x + 37, 307 + i * 23, 354, 22), $"{resident.Name}  ·  {state}", label);
            }

            Box(new Rect(x, 401, width, 282));
            Text(new Rect(x + 15, 407, 320, 27), "Village chronicle", card);
            int end = Math.Max(0, World.Events.Count - logOffset);
            for (int i = 0; i < LogPage && end - i > 0; i++)
            {
                var entry = World.Events[end - i - 1];
                float y = 442 + i * 41;
                Text(new Rect(x + 15, y, 34, 38), $"{entry.Tick:00}\n#{end - i}", logTick);
                Text(new Rect(x + 50, y, 340, 38), entry.Text, logStyle);
            }
            if (Control(new Rect(x + 15, 650, 75, 25), "Earlier", end > LogPage)) logOffset += LogPage;
            if (Control(new Rect(x + 95, 650, 75, 25), "Later", logOffset > 0)) logOffset = Math.Max(0, logOffset - LogPage);
            if (Control(new Rect(x + 175, 650, 75, 25), "Latest", logOffset > 0)) logOffset = 0;

            string relief = World.Layout.ReliefApproaches.Count > 0 ? " Two units flood the high causeway approach." : "";
            Text(new Rect(x, 691, width, 82),
                $"The board diverts up to {World.Layout.DiversionCapacity} for {World.Layout.BraceDuration} beats." +
                relief + " Ring the bell to draw Graywing to a tile.", logStyle);
        }

        private static string IntentText(GoalKind goal)
        {
            switch (goal)
            {
                case GoalKind.Investigate: return "CHECKING THE BELL";
                case GoalKind.Rescue: return "REACHING A VILLAGER";
                case GoalKind.Deliver: return "CARRYING TO THE ABBEY";
                case GoalKind.Rest: return "RESTING";
                default: return "WATCHING";
            }
        }

        private string Place(Cell cell)
        {
            if (cell.Equals(World.Layout.Landing)) return "the landing";
            if ("BFH".IndexOf(World.Terrain(cell)) >= 0) return $"the {VillageLayout.CrossingName(World.Terrain(cell))}";
            if (cell.Equals(World.Layout.Sluice)) return "the sluice";
            if (cell.Equals(World.Layout.Mill)) return "the watermill";
            if (cell.Equals(World.Layout.Tower)) return "the bell tower";
            if (cell.Equals(World.Layout.Shelter)) return "the abbey";
            return $"tile {cell}";
        }

        private void PrepareStyles()
        {
            if (title != null) return;
            circle = MakeShape((x, y) => x * x + y * y <= 1f);
            triangle = MakeShape((x, y) => Mathf.Abs(x) <= (y + 1f) / 2f);
            title = Style(38, Ink, true);
            card = Style(20, Ink, true);
            label = Style(16, Ink);
            small = Style(14, Muted);
            logTick = Style(13, Gold, true);
            logStyle = Style(14, Ink);
            logStyle.wordWrap = true;
            logStyle.alignment = TextAnchor.UpperLeft;
            button = Style(15, Ink, true);
            button.alignment = TextAnchor.MiddleCenter;
            button.hover.textColor = Gold;
            button.active.textColor = Gold;
        }

        private static Texture2D MakeShape(Func<float, float, bool> inside)
        {
            const int size = 64;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false);
            texture.hideFlags = HideFlags.HideAndDontSave;
            texture.wrapMode = TextureWrapMode.Clamp;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
                pixels[y * size + x] = new Color32(255, 255, 255,
                    (byte)(inside((x + .5f) / size * 2 - 1, (y + .5f) / size * 2 - 1) ? 255 : 0));
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        private static GUIStyle Style(int size, Color color, bool bold = false)
        {
            var style = new GUIStyle(GUI.skin.label)
            {
                fontSize = size,
                fontStyle = bold ? FontStyle.Bold : FontStyle.Normal,
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(0, 0, 0, 0)
            };
            style.normal.textColor = color;
            return style;
        }

        private static Vector2 Center(Cell cell) => Tile(cell).center;
        private static Rect Tile(Cell cell) => new Rect(BoardOrigin.x + cell.X * TileWidth,
            BoardOrigin.y + cell.Y * TileHeight, TileWidth, TileHeight);
        private static Color Tint(int hex, float alpha = 1f) =>
            new Color((hex >> 16 & 255) / 255f, (hex >> 8 & 255) / 255f, (hex & 255) / 255f, alpha);
        private static void Text(Rect rect, string text, GUIStyle style) => GUI.Label(rect, text, style);

        private static void Shape(Texture texture, Rect rect, Color tint)
        {
            if (Event.current.type != EventType.Repaint) return;
            var original = GUI.color;
            GUI.color = tint;
            GUI.DrawTexture(rect, texture);
            GUI.color = original;
        }

        private static void Fill(Rect rect, Color tint) => Shape(Texture2D.whiteTexture, rect, tint);
        private void Disc(Vector2 p, float radius, Color tint) =>
            Shape(circle, new Rect(p.x - radius, p.y - radius, radius * 2, radius * 2), tint);

        private static void Line(Vector2 a, Vector2 b, float width, Color color)
        {
            if (Event.current.type != EventType.Repaint) return;
            var matrix = GUI.matrix;
            var delta = b - a;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, a);
            Fill(new Rect(a.x, a.y - width / 2, delta.magnitude, width), color);
            GUI.matrix = matrix;
        }

        private void Tree(Vector2 p, float scale)
        {
            Fill(new Rect(p.x - 2, p.y - 5, 4, 16), Tint(0x4D4938));
            Shape(triangle, new Rect(p.x - 17 * scale, p.y - 22 * scale, 34 * scale, 29 * scale), Tint(0x294238));
            Shape(triangle, new Rect(p.x - 12 * scale, p.y - 25 * scale, 24 * scale, 23 * scale), Tint(0x527156));
        }

        private void Building(Vector2 p, Color wall, Color roof, float width, float height)
        {
            Fill(new Rect(p.x - width / 2 + 3, p.y - height + 17, width, height), Tint(0x263734, .65f));
            Fill(new Rect(p.x - width / 2, p.y - height + 13, width, height), wall);
            Shape(triangle, new Rect(p.x - width / 2 - 5, p.y - height - 7, width + 10, 23), roof);
            Fill(new Rect(p.x - 4, p.y + 1, 8, 12), Tint(0x524235));
            Fill(new Rect(p.x - 8, p.y - height + 19, 5, 6), Gold);
        }

        private void Tag(Vector2 p, string value)
        {
            float width = value.Length * 7 + 9;
            Fill(new Rect(p.x, p.y, width, 17), Tint(0x142226, .85f));
            Text(new Rect(p.x + 4, p.y, width - 4, 17), value, logTick);
        }

        private static void Box(Rect rect)
        {
            Fill(rect, Border);
            Fill(new Rect(rect.x + 1, rect.y + 1, rect.width - 2, rect.height - 2), Panel);
        }

        private bool Control(Rect rect, string text, bool enabled = true)
        {
            bool wasEnabled = GUI.enabled;
            GUI.enabled = enabled && wasEnabled;
            Fill(rect, enabled ? Border : Tint(0x30403F));
            Fill(new Rect(rect.x + 1, rect.y + 1, rect.width - 2, rect.height - 2),
                enabled && rect.Contains(Event.current.mousePosition) ? Tint(0x4A5350) : Panel);
            bool pressed = GUI.Button(rect, text, button);
            GUI.enabled = wasEnabled;
            return pressed;
        }
    }
}
