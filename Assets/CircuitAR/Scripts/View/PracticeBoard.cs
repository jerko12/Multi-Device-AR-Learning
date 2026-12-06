using System.Collections.Generic;
using UnityEngine;

namespace CircuitAR
{
    /// <summary>
    /// The practice after the demo: a private board on this headset only. One short task per tool this player holds
    /// (puzzle 1's deal): a few parts already in place, a ghost of the part to add, one instruction, and the see-through
    /// hand showing the gesture. The player's actions change only this board (nothing goes to the host but "done" and the log).
    /// When every task is done, the host hears it; puzzle 1 starts when everyone is done.
    /// </summary>
    [RequireComponent(typeof(BoardState))]
    public class PracticeBoard : MonoBehaviour
    {
        public static PracticeBoard Instance { get; private set; }

        /// <summary>The practice runs on this headset: the interaction script sends part actions here.</summary>
        public bool Active { get; private set; }
        public IReadOnlyList<Part> PartList => m_Parts;
        public CircuitRenderer Renderer { get; private set; }
        public Transform PartsRoot { get; private set; }
        public float Input => m_Config != null ? m_Config.practiceInputVoltage : 0f;
        public Solution Solution => m_Solution ??= Solver.Solve(m_Parts, Input, m_Config.loadOhms);
        /// <summary>For the sign above the board: which task, or that this player is done.</summary>
        public string Progress { get; private set; } = "";
        public bool Finished => m_Task >= m_Tasks.Count;
        /// <summary>Goes up with every change, so views (Flow dots) know when to redraw.</summary>
        public int Version { get; private set; }

        BoardState m_Board;
        BoardHud m_Hud;
        DemoHand m_Hand;
        GameConfig m_Config;
        Transform m_Root;
        JunctionDots m_Junctions;
        PartView m_Ghost;
        readonly List<Part> m_Parts = new List<Part>();
        readonly List<List<Part>> m_History = new List<List<Part>>();
        List<PracticeTask> m_Tasks = new List<PracticeTask>();
        Solution m_Solution;
        int m_Task, m_Step, m_Mask = -1, m_Seat = -1, m_Round = -1;
        ushort m_NextId;
        bool m_Dirty, m_Reported;
        float m_StartedAt, m_StepStartedAt, m_NextHand, m_AdvanceAt = -1f;

        PracticeTask CurrentTask => Finished ? null : m_Tasks[m_Task];
        PracticeStep CurrentStep => CurrentTask.Steps[m_Step];

        void Awake()
        {
            Instance = this;
            m_Board = GetComponent<BoardState>();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void Start()
        {
            if (BoardView.IsObserver) { enabled = false; return; }
            m_Hud = GetComponent<BoardHud>();
            m_Hand = GetComponent<DemoHand>();
            m_Config = m_Board.Config;

            m_Root = new GameObject("Practice Board").transform;
            m_Root.SetParent(transform, false);
            PartsRoot = new GameObject("Parts").transform;
            PartsRoot.SetParent(m_Root, false);
            Renderer = new CircuitRenderer(PartsRoot, m_Config);
            Renderer.Added += (part, pos) => Sfx.Play(Sound.Click, pos, 0.8f);
            Renderer.Adjusted += (part, pos) => Sfx.Play(Sound.Click, pos, 0.55f);
            Renderer.Removed += (part, pos) => Sfx.Play(Sound.Tick, pos, 0.6f);
            m_Junctions = new JunctionDots(PartsRoot);
            m_Root.gameObject.SetActive(false);
        }

        void Update()
        {
            var flow = GameFlow.Instance;
            var session = SessionManager.Instance;
            bool want = m_Root != null && flow != null && flow.IsSpawned && flow.State.Value.Phase == Phase.Practice &&
                        session != null && session.LocalSeat >= 0;
            if (!want)
            {
                if (Active) End();
                return;
            }

            // A new deal (someone joined or left) means new tools: start over with them.
            int mask = session.LocalToolMask, seat = session.LocalSeat, round = flow.State.Value.Round;
            if (!Active || mask != m_Mask || seat != m_Seat || round != m_Round) Begin(mask, seat, round);

            // "How to use" borrows the board for a moment.
            bool show = !HowToDemo.Showing;
            if (m_Root.gameObject.activeSelf != show) m_Root.gameObject.SetActive(show);
            if (!show) return;

            float now = Time.unscaledTime;
            if (m_AdvanceAt >= 0f)
            {
                if (now >= m_AdvanceAt) NextStep();
            }
            else if (!Finished && Practice.StepDone(CurrentTask, CurrentStep, m_Parts, Solution, m_Config.DefaultValue(PartType.Resistor)))
            {
                // Done: a short moment to see the result (the lamp), then the next step.
                Sfx.Play(Sound.Chime, transform.position, 0.6f);
                if (m_Hand != null) m_Hand.Stop();
                m_Hud.Toast(Focus(), "Done!", 1.2f);
                InteractionLog.Record("practice_step", m_Config.ToolName(CurrentTask.Tool), "",
                    $"{CurrentStep.ToString().ToLowerInvariant()};seconds={(now - m_StepStartedAt).ToString("0", System.Globalization.CultureInfo.InvariantCulture)}");
                m_AdvanceAt = now + 1.4f;
            }
            else if (!Finished && now >= m_NextHand)
            {
                ShowGesture();
                m_NextHand = now + Mathf.Max(4f, m_Config.practiceHandRepeatSeconds);
            }

            m_Hud.LocalCaption = Finished ? m_Config.practiceDoneText : m_Config.PracticeText(CurrentTask.Tool, CurrentStep);
            m_Hud.LocalCaptionAt = Finished ? new Vector2(0f, -0.05f) : Focus();

            if (!m_Dirty) return;
            m_Dirty = false;
            Renderer.Sync(m_Parts, Solution);
            m_Junctions.Sync(m_Parts, true);
        }

        // ------------------------------------------------------------------ Tasks

        void Begin(int mask, int seat, int round)
        {
            Active = true;
            m_Mask = mask;
            m_Seat = seat;
            m_Round = round;
            m_Reported = false;
            m_StartedAt = Time.unscaledTime;
            m_Tasks = Practice.For(mask, seat, m_Config.DefaultValue(PartType.Resistor));
            m_Task = 0;
            m_Root.gameObject.SetActive(true);
            InteractionLog.Record("practice_begin", "", "", m_Config.ToolList(mask, "+"));
            SetUpTask();
        }

        void End()
        {
            Active = false;
            Version++;
            m_AdvanceAt = -1f;
            if (m_Hand != null) m_Hand.Stop();
            SetGhost(false);
            m_Parts.Clear();
            m_History.Clear();
            m_Solution = null;
            if (Renderer != null) Renderer.Sync(m_Parts, Solution, false);
            m_Junctions?.Sync(m_Parts, false);
            if (m_Root != null) m_Root.gameObject.SetActive(false);
            if (m_Hud != null) m_Hud.LocalCaption = null;
            Progress = "";
        }

        void SetUpTask()
        {
            m_Step = 0;
            m_AdvanceAt = -1f;
            m_Parts.Clear();
            m_History.Clear();
            m_NextId = 0;
            Changed();
            if (Finished)
            {
                SetGhost(false);
                Progress = "All done! Waiting for the others.";
                if (!m_Reported && GameFlow.Instance != null)
                {
                    m_Reported = true;
                    GameFlow.Instance.PracticeDoneRpc(Time.unscaledTime - m_StartedAt);
                    // Point at the guide now, while there is time to look: that is where the gestures are later.
                    var guide = GetComponent<GuidePanel>();
                    if (guide != null) guide.Highlight(m_Config.guidePointerText, 10f, "practice_done");
                }
                return;
            }
            var task = CurrentTask;
            foreach (var part in task.Setup) Add(part);
            Progress = $"Tool {m_Task + 1} of {m_Tasks.Count}: {m_Config.ToolName(task.Tool)}";
            StartStep();
        }

        void NextStep()
        {
            m_AdvanceAt = -1f;
            m_Step++;
            if (m_Step < CurrentTask.Steps.Length) { StartStep(); return; }
            m_Task++;
            SetUpTask();
        }

        void StartStep()
        {
            m_StepStartedAt = Time.unscaledTime;
            m_NextHand = m_StepStartedAt + 1.2f;
            m_History.Clear(); // Undo stays within the step
            SetGhost(CurrentTask.HasGhost && CurrentStep == PracticeStep.Place);
            Sfx.Play(Sound.Tick, transform.position, 0.7f);
        }

        void SetGhost(bool show)
        {
            if (!show)
            {
                if (m_Ghost != null) { Destroy(m_Ghost.Root); m_Ghost = null; }
                return;
            }
            var ghost = CurrentTask.Ghost;
            if (m_Ghost == null) m_Ghost = new PartView(PartsRoot, ghost, m_Config, true, false, m_Config.SeatColor(m_Seat));
            else m_Ghost.SetPart(ghost);
            Anim.Pop(m_Ghost.Root.transform, 0.3f, 0.6f);
        }

        /// <summary>Where the current step happens (caption, toast).</summary>
        Vector2 Focus()
        {
            var task = CurrentTask;
            if (task == null) return Vector2.zero;
            if (CurrentStep == PracticeStep.Adjust && Practice.AdjustTarget(task, m_Parts, out var target))
                return (BoardLayout.NodePos(target.A) + BoardLayout.NodePos(target.B)) * 0.5f;
            var spot = task.HasGhost ? task.Ghost : task.Setup[0];
            return (BoardLayout.NodePos(spot.A) + BoardLayout.NodePos(spot.B)) * 0.5f;
        }

        /// <summary>The see-through hand does this step once (nothing changes on the board).</summary>
        void ShowGesture()
        {
            if (m_Hand == null) return;
            var task = CurrentTask;
            if (CurrentStep == PracticeStep.Place && task.HasGhost)
            {
                var g = task.Ghost;
                m_Hand.Play(DemoOp.Place, g.Type, g.A, g.B, g.Value, false);
            }
            else if (Practice.AdjustTarget(task, m_Parts, out var part)) m_Hand.Play(DemoOp.Adjust, part.Type, part.A, part.B, part.Value, part.Flag);
        }

        // ------------------------------------------------------------------ Actions from the interaction script

        void Add(Part part)
        {
            part.Id = ++m_NextId;
            m_Parts.Add(part);
            Changed();
        }

        void Changed()
        {
            Version++;
            m_Solution = null;
            m_Dirty = true;
        }

        void Remember()
        {
            m_History.Add(new List<Part>(m_Parts));
            if (m_History.Count > 20) m_History.RemoveAt(0);
        }

        int IndexOf(int id) => m_Parts.FindIndex(p => p.Id == id);

        public bool TryGet(int id, out Part part)
        {
            int i = IndexOf(id);
            part = i >= 0 ? m_Parts[i] : default;
            return i >= 0;
        }

        /// <returns>Why not, or null.</returns>
        public string Place(PartType type, int a, int b, float value)
        {
            var part = new Part { Type = type, A = (byte)a, B = (byte)b, Value = value, Owner = (sbyte)m_Seat };
            if (Tools.NeedsAdjacent(type)) Grid.Order(ref part.A, ref part.B);
            var error = CircuitRules.CanPlace(m_Parts, type, part.A, part.B);
            if (error != PlaceError.None) return CircuitRules.Describe(error);
            Remember();
            Add(part);
            return null;
        }

        public string Move(int id, int a, int b)
        {
            int i = IndexOf(id);
            if (i < 0) return null;
            var part = m_Parts[i];
            if (part.Owner < 0) return SetupNote;
            part.A = (byte)a;
            part.B = (byte)b;
            if (Tools.NeedsAdjacent(part.Type)) Grid.Order(ref part.A, ref part.B);
            var error = CircuitRules.CanPlace(m_Parts, part.Type, part.A, part.B, id);
            if (error != PlaceError.None) return CircuitRules.Describe(error);
            Remember();
            m_Parts[i] = part;
            Changed();
            return null;
        }

        public string Adjust(int id)
        {
            int i = IndexOf(id);
            if (i < 0) return null;
            var part = m_Parts[i];
            if (!m_Config.Adjust(ref part)) return null;
            Remember();
            m_Parts[i] = part;
            Changed();
            return null;
        }

        public string Remove(int id)
        {
            int i = IndexOf(id);
            if (i < 0) return null;
            if (m_Parts[i].Owner < 0) return SetupNote;
            Remember();
            m_Parts.RemoveAt(i);
            Changed();
            return null;
        }

        public void Undo()
        {
            if (m_History.Count == 0 || m_AdvanceAt >= 0f) return;
            m_Parts.Clear();
            m_Parts.AddRange(m_History[m_History.Count - 1]);
            m_History.RemoveAt(m_History.Count - 1);
            Changed();
        }

        const string SetupNote = "Leave this one: it is part of the practice";
    }
}
