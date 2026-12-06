using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace CircuitAR
{
    public enum DemoOp : byte { Clear, Place, Adjust, Remove, Say }

    /// <summary>One step of a tool demo. Nodes are written as on the board: "A1".."F4", "IN+", "IN-", "OUT+", "OUT-".</summary>
    [Serializable]
    public class DemoStep
    {
        public DemoOp op = DemoOp.Place;
        public PartType type;
        public string a = "";
        public string b = "";
        [Tooltip("Ohms for a resistor, volts for a battery.")]
        public float value;
        [Tooltip("Battery: flipped. Switch: closed.")]
        public bool flag;
        [Tooltip("Text for the goal panel (tutorial) or the guide page. Empty keeps the current text.")]
        public string caption = "";
        [Tooltip("Seconds to wait after this step.")]
        public float wait = 1.2f;
    }

    /// <summary>A tool: its guide page and the animated demo used in the tutorial and on the guide's mini board.</summary>
    [Serializable]
    public class ToolPage
    {
        public string name = "";
        public string plural = "";
        [TextArea] public string whatItDoes = "";
        [TextArea] public string idea = "";
        [TextArea] public string howTo = "";
        public float demoInputVoltage = 3f;
        public List<DemoStep> demo = new List<DemoStep>();
    }

    [Serializable]
    public class MilestoneConfig
    {
        public MilestoneKind kind;
        [Tooltip("Placeholders: {out} = output now, {togo} = volts still to go, {target} = target.")]
        public string text = "";
    }

    [Serializable]
    public class HintConfig
    {
        [Tooltip("The hint goes only to the player who holds this tool.")]
        public PartType tool;
        public string text = "";
    }

    [Serializable]
    public class PuzzleConfig
    {
        public string name = "Puzzle";
        public float inputVoltage = 1.5f;
        public float targetVoltage = 4.5f;
        public float tolerance = 0.2f;
        public bool requireClosedSwitch;
        [Tooltip("0 = no limit. Otherwise the battery's current may be at most this many mA, and an ammeter must measure it " +
                 "(it must carry all of the battery's current). Placeholder in texts: {ma}.")]
        public float maxMilliamps;
        public List<PartType> toolsNeeded = new List<PartType>();
        [Tooltip("At most one of these is dealt as an extra.")]
        public List<PartType> extraTools = new List<PartType>();
        [Tooltip("First box on the goal panel. Placeholders: {in}, {target}, {tol}, {ma}.")]
        public string goalText = "Get {target} V at the output (±{tol} V)";
        public List<MilestoneConfig> milestones = new List<MilestoneConfig>();
        public List<HintConfig> hints = new List<HintConfig>();
    }

    /// <summary>One controller vibration. Hands have no haptics; they get sound and visuals instead.</summary>
    [Serializable]
    public class HapticPattern
    {
        [Range(0f, 1f)] public float amplitude = 0.4f;
        [Tooltip("Seconds per pulse.")]
        public float duration = 0.03f;
        [Min(1)] public int pulses = 1;
        [Tooltip("Seconds between pulses.")]
        public float gap = 0.07f;
        [Tooltip("Added to the amplitude for each next pulse (rising = success).")]
        public float rise;

        public HapticPattern() { }
        public HapticPattern(float amplitude, float duration, int pulses = 1, float gap = 0.07f, float rise = 0f)
        {
            this.amplitude = amplitude; this.duration = duration; this.pulses = pulses; this.gap = gap; this.rise = rise;
        }
    }

    /// <summary>One pattern per kind of action, so each feels different (Meta's system haptics work the same way).</summary>
    [Serializable]
    public class HapticSet
    {
        [Tooltip("Hovering onto a snap point, ghost moves to a new spot.")]
        public HapticPattern select = new HapticPattern(0.15f, 0.015f);
        [Tooltip("Picking up a part, starting a wire, grabbing a probe.")]
        public HapticPattern grab = new HapticPattern(0.45f, 0.04f);
        [Tooltip("A part, wire or probe lands on the board.")]
        public HapticPattern place = new HapticPattern(0.75f, 0.06f);
        [Tooltip("A part is dropped off the board (removed).")]
        public HapticPattern remove = new HapticPattern(0.3f, 0.1f);
        [Tooltip("Board buttons, tapping a part to adjust it, the tool guide.")]
        public HapticPattern press = new HapticPattern(0.35f, 0.025f);
        [Tooltip("Not allowed: someone else's tool, a blocked spot, not now. Also a failed test.")]
        public HapticPattern warning = new HapticPattern(0.6f, 0.04f, 2, 0.07f);
        [Tooltip("The test passed.")]
        public HapticPattern success = new HapticPattern(0.35f, 0.05f, 3, 0.1f, 0.25f);
        [Tooltip("Something arrived on your tool shelf: new tools, a hint card.")]
        public HapticPattern notify = new HapticPattern(0.35f, 0.12f);
    }

    /// <summary>
    /// Every value you may want to change after the usability test: puzzles, milestones, the deal, guide pages, timing.
    /// The asset lives in Assets/CircuitAR/Content. Right-click the component header > "Reset to design document defaults" to start over.
    /// </summary>
    [CreateAssetMenu(menuName = "CircuitAR/Game Config", fileName = "GameConfig")]
    public class GameConfig : ScriptableObject
    {
        [Header("Session")]
        public bool tutorialFirst = true;
        public bool hintsEnabled = true;
        [Tooltip("Seconds without a new milestone before a hint card appears.")]
        public float hintAfterSeconds = 180f;
        [Tooltip("Off (default): only the player who holds a tool can remove its parts. On: anyone can remove any part.")]
        public bool anyoneCanRemove;
        public float dealSeconds = 3.5f;
        public float testSeconds = 1.4f;
        public float solvedSeconds = 4.5f;

        [Header("Parts")]
        public float[] resistorValues = { 100f, 220f, 470f, 1000f };
        public float[] batteryValues = { 1.5f, 3f };
        [Tooltip("The output is measured across this resistance. Large = readings match the school maths.")]
        public float loadOhms = 1e6f;
        [Tooltip("Output lamp: it starts to glow at this fraction of the target and gets brighter up to the target range. Above the range it turns red.")]
        [Range(0f, 0.95f)] public float lampGlowStart = 0.3f;

        [Header("Interaction")]
        [Tooltip("Snap radius around a snap point, in metres.")]
        public float snapRadius = 0.03f;
        public float pointerFadeSeconds = 0.5f;
        [Tooltip("Flow dots are on when the app starts and again whenever a session starts (tutorial or puzzle). The Flow button still turns them off.")]
        public bool flowOnAtStart = true;
        [Tooltip("How long a ping (pinch from a distance, B / Y) pulses on everyone's board.")]
        public float pingSeconds = 1.5f;
        [Tooltip("An action on a part counts as a handover if another player pointed at it within this time.")]
        public float handoverSeconds = 10f;

        [Header("Controller haptics")]
        public HapticSet haptics = new HapticSet();

        [Header("Testing")]
        [Tooltip("Show a line in front of each headset's board with what the app sees from hands and controllers. Turn off for the real sessions.")]
        public bool showInputDebug = true;

        [Header("Players")]
        public Color[] playerColors =
        {
            new Color(0.25f, 0.52f, 0.96f), new Color(0.98f, 0.50f, 0.42f),
            new Color(0.30f, 0.72f, 0.47f), new Color(0.62f, 0.45f, 0.90f),
        };
        public string[] playerColorNames = { "Blue", "Coral", "Green", "Violet" };

        [Header("Tutorial: first step, the tool shelf")]
        [Tooltip("At most 160 characters (goal panel). Shown until everyone gave a thumbs-up (or the researcher presses Start demo), then the tool demos start.")]
        [TextArea] public string trayIntroText = DefaultTrayIntro;
        [Tooltip("A demo message stays at least this long...")]
        public float readingSecondsBase = 2.5f;
        [Tooltip("...plus this per character, so longer messages stay longer.")]
        public float readingSecondsPerChar = 0.05f;

        /// <summary>How long a demo message needs to be read.</summary>
        public float ReadingTime(string text) =>
            string.IsNullOrEmpty(text) ? 0f : readingSecondsBase + readingSecondsPerChar * text.Length;

        [Tooltip("Shown after each tool demo. The next demo starts when everyone pressed NEXT (or gave a thumbs-up).")]
        public string nextText = "Got it? Everyone press NEXT (or give a thumbs-up) for the next tool.";

        [Header("Tools: one page per tool, in this order: Wire, Resistor, Battery, Switch, Voltmeter")]
        public List<ToolPage> tools = new List<ToolPage>();
        [TextArea] public string tutorialEndText = DefaultTutorialEnd;

        [Header("Practice: after the demo, each player tries their own tools on a private board")]
        [Tooltip("On: after the demo, each player gets one short task per tool they hold (puzzle 1's deal), on a board only they see. " +
                 "Puzzle 1 starts when everyone is done (the laptop can skip).")]
        public bool practiceAfterDemo = true;
        public float practiceInputVoltage = 3f;
        [Tooltip("Seconds without progress before the see-through hand shows the gesture again.")]
        public float practiceHandRepeatSeconds = 12f;
        [Tooltip("Shown at the end of the demo, instead of the text above, when practice is on.")]
        [TextArea] public string practiceReadyText = "That was the demo. Give a thumbs-up (or press READY) to try your own tools on your own board.";
        [TextArea] public string practiceGoalText = "Practice: try your own tools. Only you see your board. Puzzle 1 starts when everyone is done.";
        public string practiceWireText = "Close the loop: poke the dot at one end of the ghost wire, slide to the other end and lift.";
        [Tooltip("{tool} becomes the tool's name.")]
        public string practicePlaceText = "Pinch the {tool} on your shelf, carry it over the ghost and let go.";
        public string practiceFlipText = "Now poke the round flip icon in front of the cell. It turns round and the lamp changes.";
        public string practiceResistorText = "Now poke the resistor to change its value. Each poke picks the next value.";
        public string practiceSwitchText = "The switch is open, so the lamp is off. Poke the switch to close it.";
        public string practiceMeterText = "Pinch the voltmeter on your shelf and let go over the ghost. It measures across the lamp.";
        public string practiceAmmeterText = "Pinch the ammeter on your shelf and let go over the ghost. It sits in the loop and shows the current.";
        public string practiceDiodeText = "Now poke the round flip icon in front of the diode. Turned round, it blocks the current: the lamp goes out.";
        public string practiceDoneText = "Well done! Forgot a gesture later? The TOOL GUIDE on the left shows it again. Puzzle 1 starts when everyone is done.";
        [Tooltip("Note above the tool guide when it lights up (after the practice, and when puzzle 1 starts).")]
        public string guidePointerText = "TOOL GUIDE: forgot how a tool works? Poke it here.";

        /// <summary>The instruction for one practice step.</summary>
        public string PracticeText(PartType tool, PracticeStep step)
        {
            switch (tool)
            {
                case PartType.Wire: return practiceWireText;
                case PartType.Switch: return practiceSwitchText;
                case PartType.Voltmeter: return practiceMeterText;
                case PartType.Ammeter: return practiceAmmeterText;
                case PartType.Diode when step == PracticeStep.Adjust: return practiceDiodeText;
                case PartType.Battery when step == PracticeStep.Adjust: return practiceFlipText;
                case PartType.Resistor when step == PracticeStep.Adjust: return practiceResistorText;
                default: return practicePlaceText.Replace("{tool}", tool == PartType.Battery ? "1.5 V cell" : ToolName(tool).ToLowerInvariant());
            }
        }

        [Header("Puzzles")]
        public List<PuzzleConfig> puzzles = new List<PuzzleConfig>();
        [TextArea] public string finishedText = "All three solved. Well done! You can take off the headset.";

        static GameConfig s_Fallback;

        /// <summary>The given asset, or built-in defaults if the scene has none assigned.</summary>
        public static GameConfig OrDefault(GameConfig config)
        {
            if (config != null)
            {
                if (config.tools.Count < Tools.Count || config.puzzles.Count == 0) config.ResetToDefaults();
                else config.Sanitize();
                return config;
            }
            if (s_Fallback == null)
            {
                s_Fallback = CreateInstance<GameConfig>();
                s_Fallback.name = "GameConfig (built-in defaults)";
                s_Fallback.ResetToDefaults();
            }
            return s_Fallback;
        }

        // ------------------------------------------------------------------ Lookups

        public Color SeatColor(int seat) => seat >= 0 && seat < playerColors.Length ? playerColors[seat] : new Color(0.85f, 0.85f, 0.85f);
        public string SeatName(int seat) => seat >= 0 && seat < playerColorNames.Length ? playerColorNames[seat] : "Demo";
        public static string SeatCode(int seat) => seat >= 0 ? "P" + (seat + 1) : "R";

        public ToolPage Page(PartType tool) => tools[Mathf.Clamp((int)tool, 0, tools.Count - 1)];
        public string ToolName(PartType tool) => Page(tool).name;

        public string ToolList(int mask, string separator = ", ")
        {
            var names = new List<string>();
            for (int t = 0; t < Tools.Count; t++)
                if ((mask & (1 << t)) != 0) names.Add(Page((PartType)t).plural);
            return names.Count == 0 ? "nothing yet" : string.Join(separator, names);
        }

        public float DefaultValue(PartType type)
        {
            if (type == PartType.Resistor && resistorValues.Length > 0) return resistorValues[0];
            if (type == PartType.Battery && batteryValues.Length > 0) return batteryValues[0];
            return 0f;
        }

        /// <summary>The part after one tap: next resistor value, flipped battery, toggled switch.</summary>
        public bool Adjust(ref Part p)
        {
            switch (p.Type)
            {
                case PartType.Resistor:
                    if (resistorValues.Length == 0) return false;
                    int index = 0;
                    for (int i = 0; i < resistorValues.Length; i++)
                        if (Mathf.Approximately(resistorValues[i], p.Value)) index = i + 1;
                    p.Value = resistorValues[index % resistorValues.Length];
                    return true;
                case PartType.Battery:
                case PartType.Switch:
                case PartType.Diode:
                    p.Flag = !p.Flag;
                    return true;
                default:
                    return false;
            }
        }

        // ------------------------------------------------------------------ Text

        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string Volts(double v, string format = "0.00") => (Math.Abs(v) < 0.005 ? 0 : v).ToString(format, Inv) + " V";
        public static string Num(double v) => v.ToString("0.##", Inv);

        /// <summary>A current for the ammeter: mA, or µA when it is tiny (through the output lamp only).</summary>
        public static string Amps(double amps)
        {
            amps = Math.Abs(amps);
            if (amps >= 0.01) return (amps * 1000).ToString("0", Inv) + " mA";
            if (amps >= 0.001) return (amps * 1000).ToString("0.0", Inv) + " mA";
            if (amps >= 1e-6) return (amps * 1e6).ToString("0", Inv) + " µA";
            return "0 mA";
        }

        public static string Ohms(float ohms) =>
            ohms >= 1000f ? (ohms / 1000f).ToString("0.##", Inv) + " kΩ" : ohms.ToString("0", Inv) + " Ω";

        public static string PartLabel(Part p)
        {
            switch (p.Type)
            {
                case PartType.Resistor: return Ohms(p.Value);
                case PartType.Battery: return Num(p.Value) + " V";
                case PartType.Switch: return p.Flag ? "closed" : "open";
                default: return "";
            }
        }

        public static string Fill(string text, double input, double target, double tolerance, double output, double maxMilliamps = 0) =>
            (text ?? "")
                .Replace("{in}", Num(input)).Replace("{target}", Num(target)).Replace("{tol}", Num(tolerance)).Replace("{ma}", Num(maxMilliamps))
                .Replace("{out}", Num(Math.Round(output, 2))).Replace("{togo}", Num(Math.Round(Math.Abs(target - output), 2)));

        // ------------------------------------------------------------------ Defaults from the design document

        /// <summary>
        /// Drops entries for tools that no longer exist (the Voltage lens was removed), keeping every other edit.
        /// Returns true if anything changed.
        /// </summary>
        public bool Sanitize()
        {
            bool changed = false;
            if (tools.Count > Tools.Count) { tools.RemoveRange(Tools.Count, tools.Count - Tools.Count); changed = true; }
            foreach (var page in tools) changed |= page.demo.RemoveAll(st => (int)st.type >= Tools.Count) > 0;
            foreach (var puzzle in puzzles)
            {
                changed |= puzzle.toolsNeeded.RemoveAll(t => (int)t >= Tools.Count) > 0;
                changed |= puzzle.extraTools.RemoveAll(t => (int)t >= Tools.Count) > 0;
                changed |= puzzle.hints.RemoveAll(h => (int)h.tool >= Tools.Count) > 0;
            }
            if (string.IsNullOrEmpty(trayIntroText) || trayIntroText.Length > 160 || trayIntroText.Contains("palm"))
            {
                trayIntroText = DefaultTrayIntro;
                changed = true;
            }
            if (string.IsNullOrEmpty(nextText))
            {
                nextText = "Got it? Everyone press NEXT (or give a thumbs-up) for the next tool.";
                changed = true;
            }
            if (haptics == null)
            {
                haptics = new HapticSet();
                changed = true;
            }
            if (tutorialEndText != null && !tutorialEndText.Contains("Flow"))
            {
                tutorialEndText = DefaultTutorialEnd;
                changed = true;
            }
            return changed;
        }

        void OnValidate() => Sanitize();

        // Goal boxes hold at most 160 characters.
        const string DefaultTrayIntro = "Your tools will sit on the shelf at the front of your board. " +
                                        "First, a short demo of each tool. Thumbs-up when you are ready to watch.";

        const string DefaultTutorialEnd = "Press Flow at the bottom of the board to see the electricity move. " +
                                          "When you all agree, give a thumbs-up (or press TEST) to start.";

        [ContextMenu("Reset to design document defaults")]
        public void ResetToDefaults()
        {
            tools = DefaultTools();
            puzzles = DefaultPuzzles();
        }

        static DemoStep Step(DemoOp op, PartType type, string a, string b, float value = 0f, bool flag = false, string caption = "", float wait = 1.1f) =>
            new DemoStep { op = op, type = type, a = a, b = b, value = value, flag = flag, caption = caption, wait = wait };

        static DemoStep Say(string caption, float wait = 2.5f) => new DemoStep { op = DemoOp.Say, caption = caption, wait = wait };
        static DemoStep Clear(string caption = "", float wait = 0.6f) => new DemoStep { op = DemoOp.Clear, caption = caption, wait = wait };

        static List<ToolPage> DefaultTools()
        {
            const PartType W = PartType.Wire, R = PartType.Resistor, B = PartType.Battery, S = PartType.Switch, V = PartType.Voltmeter,
                A = PartType.Ammeter, D = PartType.Diode;
            return new List<ToolPage>
            {
                new ToolPage
                {
                    name = "Wire", plural = "Wires",
                    whatItDoes = "Joins two dots. Both ends get the same voltage.",
                    idea = "A wire keeps both ends at the same voltage.",
                    howTo = "Poke a dot, slide to another dot, lift.",
                    demo = new List<DemoStep>
                    {
                        Clear("Wire: connects two points."),
                        Step(DemoOp.Place, W, "IN+", "OUT+", caption: "One wire for the + path..."),
                        Step(DemoOp.Place, W, "OUT-", "IN-", caption: "...and one for the way back. Now the loop is closed.", wait: 3f),
                        Say("See the moving dots? That is the current: out of the battery's +, through the lamp, and back to -.", 3.5f),
                        Say("A wire keeps both ends at the same voltage: 3 V in, 3 V out.", 3f),
                        Step(DemoOp.Remove, W, "OUT-", "IN-", caption: "To remove a wire, pinch it and drop it off the board. The loop is open: no more dots.", wait: 3f),
                    },
                },
                new ToolPage
                {
                    name = "Resistor", plural = "Resistors",
                    whatItDoes = "Takes away voltage. A bigger value takes more.",
                    idea = "Voltage drops across resistance (Ohm's law).",
                    howTo = "Poke it for the next value: 100 Ω, 220 Ω, 470 Ω, 1 kΩ.",
                    demo = new List<DemoStep>
                    {
                        Clear("Resistor: voltage drops across it."),
                        Step(DemoOp.Place, W, "IN+", "C1", wait: 0.5f),
                        Step(DemoOp.Place, W, "OUT-", "IN-", wait: 0.5f),
                        Step(DemoOp.Place, W, "D3", "IN-", wait: 0.5f),
                        Step(DemoOp.Place, W, "D1", "OUT+", wait: 0.8f),
                        Step(DemoOp.Place, R, "C1", "D1", 1000f, caption: "One resistor in the + path..."),
                        Step(DemoOp.Place, R, "D1", "D2", 1000f, wait: 0.7f),
                        Step(DemoOp.Place, W, "D2", "D3", caption: "...and one down to the way back. They share the 3 V.", wait: 3f),
                        Step(DemoOp.Adjust, R, "C1", "D1", caption: "Poke a resistor to change its value. The output changes with it.", wait: 2.5f),
                        Step(DemoOp.Adjust, R, "C1", "D1", wait: 2f),
                    },
                },
                new ToolPage
                {
                    name = "Battery cell", plural = "Battery cells",
                    whatItDoes = "Adds 1.5 V or 3 V. Turned round, it takes it away.",
                    idea = "Voltages in series add up. A flipped cell subtracts.",
                    howTo = "Poke the round flip icon to turn the cell round.",
                    demo = new List<DemoStep>
                    {
                        Clear("Battery cell: adds its voltage."),
                        Step(DemoOp.Place, W, "IN+", "C1", wait: 0.5f),
                        Step(DemoOp.Place, W, "D1", "OUT+", wait: 0.5f),
                        Step(DemoOp.Place, W, "OUT-", "IN-", wait: 0.8f),
                        Step(DemoOp.Place, B, "C1", "D1", 1.5f, caption: "3 V in, plus a 1.5 V cell: 4.5 V out.", wait: 3f),
                        Step(DemoOp.Adjust, B, "C1", "D1", caption: "Poke the flip icon to turn it round. Now it works against the input: 1.5 V out.", wait: 3f),
                        Step(DemoOp.Adjust, B, "C1", "D1", wait: 1.5f),
                    },
                },
                new ToolPage
                {
                    name = "Switch", plural = "Switches",
                    whatItDoes = "Closed lets the current through. Open stops it.",
                    idea = "No closed loop means no current.",
                    howTo = "Poke it to open or close it.",
                    demo = new List<DemoStep>
                    {
                        Clear("Switch: opens or closes the loop."),
                        Step(DemoOp.Place, W, "IN+", "C1", wait: 0.5f),
                        Step(DemoOp.Place, W, "D1", "OUT+", wait: 0.5f),
                        Step(DemoOp.Place, W, "OUT-", "IN-", wait: 0.8f),
                        Step(DemoOp.Place, S, "C1", "D1", caption: "Open: no closed loop, nothing at the output.", wait: 3f),
                        Step(DemoOp.Adjust, S, "C1", "D1", caption: "Poke it to close it: the loop is closed.", wait: 3f),
                    },
                },
                new ToolPage
                {
                    name = "Voltmeter", plural = "Voltmeter",
                    whatItDoes = "Shows the voltage between its two probes. Everyone sees it.",
                    idea = "Voltage is a difference between two points.",
                    howTo = "Pinch a probe and move it to another dot.",
                    demo = new List<DemoStep>
                    {
                        Clear("Voltmeter: measures between its two probes."),
                        Step(DemoOp.Place, W, "IN+", "C1", wait: 0.4f),
                        Step(DemoOp.Place, W, "D1", "OUT+", wait: 0.4f),
                        Step(DemoOp.Place, W, "OUT-", "IN-", wait: 0.4f),
                        Step(DemoOp.Place, W, "D3", "IN-", wait: 0.4f),
                        Step(DemoOp.Place, W, "D2", "D3", wait: 0.4f),
                        Step(DemoOp.Place, R, "C1", "D1", 1000f, wait: 0.4f),
                        Step(DemoOp.Place, R, "D1", "D2", 470f, wait: 0.8f),
                        Step(DemoOp.Place, V, "C1", "D1", caption: "Across the first resistor: this is the voltage it takes.", wait: 3.5f),
                        Step(DemoOp.Remove, V, "C1", "D1", wait: 0.4f),
                        Step(DemoOp.Place, V, "D1", "D2", caption: "Across the second one: the rest. Everyone can read it.", wait: 3.5f),
                    },
                },
                new ToolPage
                {
                    name = "Ammeter", plural = "Ammeter",
                    whatItDoes = "Shows the current through it, in mA. Everyone sees the reading.",
                    idea = "Current is the same all the way round a single loop.",
                    howTo = "Put it in the loop, like a piece of wire, so the current runs through it.",
                    demo = new List<DemoStep>
                    {
                        Clear("Ammeter: measures the current that runs through it."),
                        Step(DemoOp.Place, W, "IN+", "C1", wait: 0.4f),
                        Step(DemoOp.Place, W, "D1", "OUT+", wait: 0.4f),
                        Step(DemoOp.Place, W, "OUT-", "IN-", wait: 0.4f),
                        Step(DemoOp.Place, W, "D3", "IN-", wait: 0.4f),
                        Step(DemoOp.Place, W, "D2", "D3", wait: 0.4f),
                        Step(DemoOp.Place, R, "D1", "D2", 1000f, wait: 0.8f),
                        Step(DemoOp.Place, A, "C1", "D1", caption: "In the loop, like a piece of wire: 3 mA comes from the battery.", wait: 3.5f),
                        Step(DemoOp.Adjust, R, "D1", "D2", caption: "A smaller resistor lets more current through: 30 mA.", wait: 3.5f),
                    },
                },
                new ToolPage
                {
                    name = "Diode", plural = "Diodes",
                    whatItDoes = "Lets current through one way only, and takes 0.7 V. Turned round, it blocks.",
                    idea = "Current has a direction: out of the battery's +, back into its -.",
                    howTo = "Poke the round flip icon to turn the diode round.",
                    demo = new List<DemoStep>
                    {
                        Clear("Diode: lets the current through one way only."),
                        Step(DemoOp.Place, W, "IN+", "C1", wait: 0.4f),
                        Step(DemoOp.Place, W, "D1", "OUT+", wait: 0.4f),
                        Step(DemoOp.Place, W, "OUT-", "IN-", wait: 0.8f),
                        Step(DemoOp.Place, D, "C1", "D1", caption: "Pointing the way the current flows: it lets it through and takes 0.7 V. 3 V in, 2.3 V out.", wait: 3.5f),
                        Step(DemoOp.Adjust, D, "C1", "D1", caption: "Turned round, it blocks: no current, the lamp goes out.", wait: 3f),
                        Step(DemoOp.Adjust, D, "C1", "D1", wait: 1.5f),
                    },
                },
            };
        }

        static List<PuzzleConfig> DefaultPuzzles()
        {
            const PartType W = PartType.Wire, R = PartType.Resistor, B = PartType.Battery, S = PartType.Switch, V = PartType.Voltmeter,
                A = PartType.Ammeter, D = PartType.Diode;
            return new List<PuzzleConfig>
            {
                new PuzzleConfig
                {
                    // Cells only make steps of 1.5 V (1.5 in: 3 or 4.5 V out). 3.8 V needs the diode's 0.7 V: 1.5 + 3 - 0.7.
                    // A cell or the diode the wrong way round blocks the loop: the useful mistake of this puzzle.
                    name = "Power up", inputVoltage = 1.5f, targetVoltage = 3.8f, tolerance = 0.2f,
                    toolsNeeded = new List<PartType> { B, W, D, V },
                    extraTools = new List<PartType> { S },
                    milestones = new List<MilestoneConfig>
                    {
                        new MilestoneConfig { kind = MilestoneKind.LoopClosed, text = "The loop is closed." },
                        new MilestoneConfig { kind = MilestoneKind.RightDirection, text = "Output is {out} V, {togo} V to go." },
                        new MilestoneConfig { kind = MilestoneKind.InRange, text = "The output is in range. Agree and test!" },
                    },
                    hints = new List<HintConfig>
                    {
                        new HintConfig { tool = W, text = "Your wires can close the loop: output - needs a way back to input -." },
                        new HintConfig { tool = B, text = "Your battery cells can add voltage. Which way round do they go?" },
                        new HintConfig { tool = D, text = "Cells only make steps of 1.5 V. Your diode takes 0.7 V, if it points the way the current flows." },
                    },
                },
                new PuzzleConfig
                {
                    // At most 5 mA rules out the small resistors (470 over 1k draws 6 mA): 1k over 2 x 1k draws 3 mA.
                    name = "Drop it", inputVoltage = 9f, targetVoltage = 6f, tolerance = 0.2f, maxMilliamps = 5f,
                    goalText = "Get {target} V at the output (±{tol} V), with at most {ma} mA from the battery. The ammeter must measure it.",
                    toolsNeeded = new List<PartType> { R, W, A, V },
                    extraTools = new List<PartType> { S },
                    milestones = new List<MilestoneConfig>
                    {
                        new MilestoneConfig { kind = MilestoneKind.LoopClosed, text = "The loop is closed." },
                        new MilestoneConfig { kind = MilestoneKind.AmmeterInLoop, text = "The ammeter measures the battery's current. At most {ma} mA?" },
                        new MilestoneConfig { kind = MilestoneKind.RightDirection, text = "Output is {out} V, {togo} V to go." },
                        new MilestoneConfig { kind = MilestoneKind.InRange, text = "The output is in range. Current low enough? Then agree and test!" },
                    },
                    hints = new List<HintConfig>
                    {
                        new HintConfig { tool = R, text = "Your resistors could lower the voltage. One alone is not enough: the current needs a second way back." },
                        new HintConfig { tool = V, text = "Measure across each resistor with your voltmeter: where does the voltage go? (Or press Flow.)" },
                        new HintConfig { tool = A, text = "Put your ammeter where all the battery's current passes, like a wire in the loop. Bigger resistors, less current." },
                    },
                },
                new PuzzleConfig
                {
                    name = "Mixed", inputVoltage = 3f, targetVoltage = 4f, tolerance = 0.2f, requireClosedSwitch = true,
                    goalText = "Get {target} V at the output (±{tol} V). The loop must run through a closed switch.",
                    toolsNeeded = new List<PartType> { W, R, B, S, V },
                    milestones = new List<MilestoneConfig>
                    {
                        new MilestoneConfig { kind = MilestoneKind.LoopClosed, text = "The loop is closed." },
                        new MilestoneConfig { kind = MilestoneKind.SwitchInLoop, text = "The switch is in the loop and closed." },
                        new MilestoneConfig { kind = MilestoneKind.InRange, text = "The output is in range. Agree and test!" },
                    },
                    hints = new List<HintConfig>
                    {
                        new HintConfig { tool = B, text = "3 V is less than the target. Your battery cells can lift it first." },
                        new HintConfig { tool = R, text = "Too high now? Your resistors can bring it down, like in the last puzzle." },
                        new HintConfig { tool = S, text = "Your switch has to be in the loop, and closed." },
                    },
                },
            };
        }
    }

    /// <summary>Plays a list of <see cref="DemoStep"/>s over time. The host uses it for the tutorial, the guide for its mini board.</summary>
    public class DemoRunner
    {
        public Action OnClear;
        public Action<Part> OnPlace;
        /// <summary>(type, a, b)</summary>
        public Action<PartType, int, int> OnAdjust, OnRemove;
        public Action<string> OnSay;
        /// <summary>(caption, a, b): the caption and the snap points of its step (-1 if the step has none).</summary>
        public Action<string, int, int> OnCaption;
        /// <summary>Seconds a caption needs to be read; a step with a caption waits at least this long.</summary>
        public Func<string, float> ReadingTime;
        /// <summary>Called when a step starts: shows how it is done (the demo hand) and returns how many seconds
        /// until the step should take effect. The step's caption shows from the start, so it is read while the hand moves.</summary>
        public Func<DemoStep, float> Lead;

        IList<DemoStep> m_Steps;
        int m_Index;
        float m_Wait, m_LeadTime;
        bool m_Leading;

        public bool Running => m_Steps != null && (m_Index < m_Steps.Count || m_Wait > 0f);

        public void Start(IList<DemoStep> steps)
        {
            m_Steps = steps;
            m_Index = 0;
            m_Wait = 0f;
            m_Leading = false;
        }

        public void Stop()
        {
            m_Steps = null;
            m_Leading = false;
        }

        /// <summary>Returns true while the demo is still running.</summary>
        public bool Tick(float deltaTime)
        {
            if (m_Steps == null) return false;
            m_Wait -= deltaTime;
            while (m_Wait <= 0f && m_Index < m_Steps.Count)
            {
                var step = m_Steps[m_Index];
                if (!m_Leading)
                {
                    m_Leading = true;
                    Say(step);
                    m_LeadTime = Lead != null ? Mathf.Max(0f, Lead(step)) : 0f;
                    if (m_LeadTime > 0f) { m_Wait = m_LeadTime; continue; }
                }
                m_Leading = false;
                m_Index++;
                Apply(step);
                float reading = ReadingTime != null && !string.IsNullOrEmpty(step.caption) ? ReadingTime(step.caption) : 0f;
                m_Wait = Mathf.Max(0.05f, step.wait, reading - m_LeadTime);
            }
            return Running;
        }

        void Apply(DemoStep step)
        {
            int a = Grid.Parse(step.a), b = Grid.Parse(step.b);
            switch (step.op)
            {
                case DemoOp.Clear:
                    OnClear?.Invoke();
                    break;
                case DemoOp.Place:
                    if (a < 0) break;
                    if (b < 0) b = a;
                    OnPlace?.Invoke(new Part { Type = step.type, A = (byte)a, B = (byte)b, Value = step.value, Flag = step.flag, Owner = -1 });
                    break;
                case DemoOp.Adjust:
                    if (a >= 0 && b >= 0) OnAdjust?.Invoke(step.type, a, b);
                    break;
                case DemoOp.Remove:
                    if (a >= 0) OnRemove?.Invoke(step.type, a, b < 0 ? a : b);
                    break;
            }
        }

        void Say(DemoStep step)
        {
            if (string.IsNullOrEmpty(step.caption)) return;
            OnSay?.Invoke(step.caption);
            OnCaption?.Invoke(step.caption, Grid.Parse(step.a), Grid.Parse(step.b));
        }
    }
}
