using System;
using System.Globalization;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace CircuitAR
{
    public enum Phase : byte
    {
        /// <summary>Waiting for players. Everyone places and pins their board.</summary>
        Lobby,
        /// <summary>The board shows each tool in a short animated demo.</summary>
        Tutorial,
        /// <summary>A new round: tools are dealt.</summary>
        Dealing,
        Building,
        /// <summary>Everyone gave a thumbs-up, the test runs.</summary>
        Testing,
        Solved,
        Finished,
        /// <summary>
        /// After the demo: each player tries the tools they hold (puzzle 1's deal) on a private board, one short task per tool.
        /// Votes holds who is done. Puzzle 1 starts, with the same deal, when everyone is done.
        /// </summary>
        Practice,
    }

    public struct RoundState : INetworkSerializable, IEquatable<RoundState>
    {
        public Phase Phase;
        public bool Paused;
        /// <summary>0-based puzzle, -1 outside the puzzles.</summary>
        public sbyte Puzzle;
        public float Input, Target, Tolerance;
        public bool RequireSwitch;
        /// <summary>Bit per seat: thumbs-up for the test.</summary>
        public byte Votes;
        public byte FailedTests;
        /// <summary>Output at the last failed test (only if <see cref="LastTestValid"/>).</summary>
        public float LastTest;
        public bool LastTestValid;
        /// <summary>Goes up with every new deal.</summary>
        public byte Round;
        /// <summary>Tutorial: the tool being shown, -1 otherwise.</summary>
        public sbyte DemoTool;
        /// <summary>Tutorial is done and waits for a thumbs-up from everyone.</summary>
        public bool AwaitingReady;
        /// <summary>Tutorial, first step: a note about the tool shelf. The demos start when everyone gave a thumbs-up (Votes).</summary>
        public bool TrayIntro;
        /// <summary>Tutorial: one tool demo has finished; the next starts when everyone pressed NEXT (Votes).</summary>
        public bool AwaitingNext;

        public bool HasTarget => Phase == Phase.Dealing || Phase == Phase.Building || Phase == Phase.Testing || Phase == Phase.Solved;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref Phase);
            s.SerializeValue(ref Paused);
            s.SerializeValue(ref Puzzle);
            s.SerializeValue(ref Input);
            s.SerializeValue(ref Target);
            s.SerializeValue(ref Tolerance);
            s.SerializeValue(ref RequireSwitch);
            s.SerializeValue(ref Votes);
            s.SerializeValue(ref FailedTests);
            s.SerializeValue(ref LastTest);
            s.SerializeValue(ref LastTestValid);
            s.SerializeValue(ref Round);
            s.SerializeValue(ref DemoTool);
            s.SerializeValue(ref AwaitingReady);
            s.SerializeValue(ref TrayIntro);
            s.SerializeValue(ref AwaitingNext);
        }

        public bool Equals(RoundState o) =>
            Phase == o.Phase && Paused == o.Paused && Puzzle == o.Puzzle && Input.Equals(o.Input) && Target.Equals(o.Target) &&
            Tolerance.Equals(o.Tolerance) && RequireSwitch == o.RequireSwitch && Votes == o.Votes && FailedTests == o.FailedTests &&
            LastTest.Equals(o.LastTest) && LastTestValid == o.LastTestValid && Round == o.Round && DemoTool == o.DemoTool &&
            AwaitingReady == o.AwaitingReady && TrayIntro == o.TrayIntro && AwaitingNext == o.AwaitingNext;
    }

    /// <summary>
    /// Session flow on the host: tutorial demos, then three puzzles, each with a new random deal.
    /// A failed test sends the group back to building with the same tools. There is no score and no timer.
    /// </summary>
    [RequireComponent(typeof(BoardState))]
    [DisallowMultipleComponent]
    public class GameFlow : NetworkBehaviour
    {
        public static GameFlow Instance { get; private set; }

        public NetworkVariable<RoundState> State = new NetworkVariable<RoundState>(new RoundState { Puzzle = -1, DemoTool = -1 });
        /// <summary>Text boxes on the goal panel, the same for everyone.</summary>
        public NetworkList<FixedString512Bytes> GoalBoxes;
        /// <summary>Tutorial: the current explanation, shown on a bar close to the part it is about (and on the goal panel).</summary>
        public NetworkVariable<FixedString512Bytes> Caption = new NetworkVariable<FixedString512Bytes>();
        /// <summary>Board position the caption is about.</summary>
        public NetworkVariable<Vector2> CaptionAt = new NetworkVariable<Vector2>();

        public event Action<RoundState, RoundState> StateChanged;
        public event Action GoalsChanged;
        /// <summary>A hint card, sent to one player only so they have to share it.</summary>
        public event Action<string> HintReceived;

        BoardState m_Board;
        GameConfig Config => m_Board.Config;

        // Host only.
        readonly DemoRunner m_Demo = new DemoRunner();
        float m_Timer, m_SinceProgress;
        // For the log (RQ3, trial and error): when the circuit last changed, and how often since the last test.
        float m_LastChangeAt;
        int m_ChangesSinceTest;
        int m_MilestoneMask, m_HintsGiven;

        void Awake()
        {
            Instance = this;
            m_Board = GetComponent<BoardState>();
            GoalBoxes = new NetworkList<FixedString512Bytes>();

            m_Demo.OnClear = () => { m_Board.ServerClear(); GoalBoxes.Clear(); };
            m_Demo.OnPlace = part => m_Board.ServerPlace(part);
            m_Demo.OnAdjust = (type, a, b) => m_Board.ServerAdjustAt(type, a, b);
            m_Demo.OnRemove = (type, a, b) => m_Board.ServerRemoveAt(type, a, b);
            m_Demo.OnSay = AddGoalBox;
            m_Demo.ReadingTime = text => Config.ReadingTime(text);
            m_Demo.Lead = step =>
            {
                float lead = DemoHand.LeadTime(step);
                if (lead > 0f) DemoGestureRpc((byte)step.op, (byte)step.type, (sbyte)Grid.Parse(step.a), (sbyte)Grid.Parse(step.b), step.value, step.flag);
                return lead;
            };
            m_Demo.OnCaption = (text, a, b) =>
            {
                if (a >= 0) m_CaptionFocus = (BoardLayout.NodePos(a) + BoardLayout.NodePos(b >= 0 ? b : a)) * 0.5f;
                SetCaption(text, m_CaptionFocus);
            };
        }

        Vector2 m_CaptionFocus;

        /// <summary>Host: the caption bar text and where it hovers. Empty text hides it.</summary>
        void SetCaption(string text, Vector2 at)
        {
            if (!IsServer) return;
            text ??= "";
            if (text.Length > 200) text = text.Substring(0, 200);
            Caption.Value = new FixedString512Bytes(text);
            CaptionAt.Value = at;
        }

        public override void OnNetworkSpawn()
        {
            State.OnValueChanged += OnStateChanged;
            GoalBoxes.OnListChanged += OnGoalsChanged;
            if (IsServer && SessionManager.Instance != null) SessionManager.Instance.ServerRosterChanged += OnRosterChanged;
            m_Board.Touch();
            StateChanged?.Invoke(State.Value, State.Value);
            GoalsChanged?.Invoke();
        }

        public override void OnNetworkDespawn()
        {
            State.OnValueChanged -= OnStateChanged;
            GoalBoxes.OnListChanged -= OnGoalsChanged;
            if (SessionManager.Instance != null) SessionManager.Instance.ServerRosterChanged -= OnRosterChanged;
        }

        void OnStateChanged(RoundState before, RoundState now)
        {
            if (!before.Input.Equals(now.Input)) m_Board.Touch();
            StateChanged?.Invoke(before, now);
        }

        void OnGoalsChanged(NetworkListEvent<FixedString512Bytes> _) => GoalsChanged?.Invoke();

        // ------------------------------------------------------------------ Queries (any side)

        public bool CanEdit => IsSpawned && State.Value.Phase == Phase.Building && !State.Value.Paused;
        public bool CanVote => IsSpawned && !State.Value.Paused &&
                               (State.Value.Phase == Phase.Building ||
                                (State.Value.Phase == Phase.Tutorial && (State.Value.TrayIntro || State.Value.AwaitingReady || State.Value.AwaitingNext)));

        public PuzzleConfig Puzzle
        {
            get
            {
                int i = State.Value.Puzzle;
                return i >= 0 && i < Config.puzzles.Count ? Config.puzzles[i] : null;
            }
        }

        /// <summary>For the log: "1".."3", "tutorial" or empty.</summary>
        public string PuzzleLabel
        {
            get
            {
                if (!IsSpawned) return "";
                var s = State.Value;
                if (s.Phase == Phase.Tutorial) return "tutorial";
                if (s.Phase == Phase.Practice) return "practice";
                return s.Puzzle >= 0 ? (s.Puzzle + 1).ToString(CultureInfo.InvariantCulture) : "";
            }
        }

        // ------------------------------------------------------------------ Researcher controls (host)

        public void ServerStartSession()
        {
            if (Config.tutorialFirst) ServerStartTutorial();
            else ServerStartPuzzle(0);
        }

        public void ServerStartTutorial()
        {
            if (!IsServer) return;
            SessionManager.Instance?.ServerSetAllMasks(0);
            Write("tutorial_start");
            m_Demo.Stop();
            m_Board.ServerClear();
            GoalBoxes.Clear();
            AddGoalBox(Config.trayIntroText);
            SetCaption(Config.trayIntroText, new Vector2(0f, -0.15f)); // near the front edge, above the shelf
            SetState(new RoundState { Phase = Phase.Tutorial, Puzzle = -1, DemoTool = -1, Round = State.Value.Round, TrayIntro = true });
        }

        /// <param name="keepDeal">Keep the tools dealt for the practice (puzzle 1 right after it).</param>
        public void ServerStartPuzzle(int index, bool keepDeal = false)
        {
            if (!IsServer) return;
            m_Demo.Stop();
            if (index < 0 || index >= Config.puzzles.Count) { ServerFinish(); return; }
            var puzzle = Config.puzzles[index];

            m_Board.ServerClear();
            SetCaption("", Vector2.zero);
            m_MilestoneMask = 0;
            m_HintsGiven = 0;
            m_SinceProgress = 0f;
            m_Timer = keepDeal ? 0.3f : Config.dealSeconds;
            m_LastChangeAt = Time.unscaledTime;
            m_ChangesSinceTest = 0;

            SetState(new RoundState
            {
                Phase = Phase.Dealing, Puzzle = (sbyte)index, DemoTool = -1,
                Input = puzzle.inputVoltage, Target = puzzle.targetVoltage, Tolerance = puzzle.tolerance,
                RequireSwitch = puzzle.requireClosedSwitch, Round = (byte)(State.Value.Round + 1),
            });
            m_Board.Touch();

            GoalBoxes.Clear();
            AddGoalBox(GameConfig.Fill(puzzle.goalText, puzzle.inputVoltage, puzzle.targetVoltage, puzzle.tolerance, 0, puzzle.maxMilliamps));
            Write("puzzle_start", puzzle.name, $"in={GameConfig.Num(puzzle.inputVoltage)};target={GameConfig.Num(puzzle.targetVoltage)}" +
                (keepDeal ? ";kept_practice_deal" : ""));
            if (!keepDeal) Deal("deal");
        }

        /// <summary>
        /// After the demo: deal puzzle 1's tools now, so each player practises exactly the tools they will use first.
        /// The practice itself runs on each headset; the host only waits for "done" from everyone.
        /// </summary>
        public void ServerStartPractice()
        {
            if (!IsServer || Config.puzzles.Count == 0) { ServerStartPuzzle(0); return; }
            m_Demo.Stop();
            m_Board.ServerClear();
            GoalBoxes.Clear();
            AddGoalBox(Config.practiceGoalText);
            SetCaption("", Vector2.zero);
            SetState(new RoundState
            {
                Phase = Phase.Practice, Puzzle = -1, DemoTool = -1, Input = Config.practiceInputVoltage,
                Round = (byte)(State.Value.Round + 1),
            });
            Write("practice_start");
            Deal("deal", Config.puzzles[0]);
        }

        /// <summary>Laptop: everyone on to puzzle 1 now, done or not.</summary>
        public void ServerSkipPractice()
        {
            if (!IsServer || State.Value.Phase != Phase.Practice) return;
            Write("practice_skip", "", $"done={State.Value.Votes}");
            ServerStartPuzzle(0, true);
        }

        /// <summary>A player finished all their practice tasks.</summary>
        [Rpc(SendTo.Server)]
        public void PracticeDoneRpc(float seconds, RpcParams rpcParams = default)
        {
            ulong sender = rpcParams.Receive.SenderClientId;
            var session = SessionManager.Instance;
            var s = State.Value;
            if (s.Phase != Phase.Practice || session == null || !session.TryGetParticipant(sender, out var who)) return;
            byte done = (byte)(s.Votes | (1 << who.Seat));
            if (done == s.Votes) return;
            s.Votes = done;
            SetState(s);
            InteractionLog.Instance?.ServerWrite(sender, "practice_done", "", "", "seconds=" + seconds.ToString("0", CultureInfo.InvariantCulture));
            int everyone = session.SeatMask;
            if (everyone != 0 && (done & everyone) == everyone) ServerStartPuzzle(0, true);
        }

        /// <summary>New random deal for the running puzzle (also used when someone joins or leaves mid-round).</summary>
        public void ServerRedeal()
        {
            if (!IsServer || Puzzle == null) return;
            var s = State.Value;
            s.Votes = 0;
            s.Round++;
            SetState(s);
            Deal("redeal");
        }

        public void ServerTogglePause(string by = "R")
        {
            if (!IsServer) return;
            var s = State.Value;
            if (s.Phase == Phase.Lobby || s.Phase == Phase.Finished) return;
            s.Paused = !s.Paused;
            SetState(s);
            InteractionLog.Instance?.ServerWriteAs(by, s.Paused ? "pause" : "resume");
        }

        public void ServerBackToLobby()
        {
            if (!IsServer) return;
            m_Demo.Stop();
            m_Board.ServerClear();
            GoalBoxes.Clear();
            SetCaption("", Vector2.zero);
            SessionManager.Instance?.ServerSetAllMasks(0);
            SetState(new RoundState { Phase = Phase.Lobby, Puzzle = -1, DemoTool = -1, Round = State.Value.Round });
            Write("back_to_lobby");
        }

        void ServerFinish()
        {
            m_Board.ServerClear();
            SessionManager.Instance?.ServerSetAllMasks(0);
            GoalBoxes.Clear();
            SetCaption("", Vector2.zero);
            AddGoalBox(Config.finishedText);
            SetState(new RoundState { Phase = Phase.Finished, Puzzle = -1, DemoTool = -1, Round = State.Value.Round });
            Write("session_end");
        }

        // ------------------------------------------------------------------ Requests from the headsets

        /// <summary>Thumbs-up (or the Test button). The test starts when every player has voted.</summary>
        [Rpc(SendTo.Server)]
        public void VoteRpc(bool on, RpcParams rpcParams = default)
        {
            ulong sender = rpcParams.Receive.SenderClientId;
            var session = SessionManager.Instance;
            if (!CanVote || session == null || !session.TryGetParticipant(sender, out var who)) return;

            var s = State.Value;
            byte votes = on ? (byte)(s.Votes | (1 << who.Seat)) : (byte)(s.Votes & ~(1 << who.Seat));
            if (votes == s.Votes) return;
            s.Votes = votes;
            SetState(s);
            InteractionLog.Instance?.ServerWrite(sender, on ? "vote" : "unvote");

            int everyone = session.SeatMask;
            if (everyone == 0 || (votes & everyone) != everyone) return;

            if (s.Phase == Phase.Tutorial && s.TrayIntro) ServerBeginDemos("everyone");
            else if (s.Phase == Phase.Tutorial && s.AwaitingNext) ServerNextDemo("everyone");
            else if (s.Phase == Phase.Tutorial && Config.practiceAfterDemo) ServerStartPractice();
            else if (s.Phase == Phase.Tutorial) ServerStartPuzzle(0);
            else
            {
                s.Phase = Phase.Testing;
                SetState(s);
                m_Timer = Config.testSeconds;
                float since = Time.unscaledTime - m_LastChangeAt;
                Write("test_start", "", $"since_change={since.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)};changes={m_ChangesSinceTest}");
                m_ChangesSinceTest = 0;
            }
        }

        [Rpc(SendTo.SpecifiedInParams)]
        void HintRpc(string text, RpcParams rpcParams) => HintReceived?.Invoke(text);

        // ------------------------------------------------------------------ Host loop

        void Update()
        {
            if (!IsSpawned || !IsServer) return;
            var s = State.Value;
            if (s.Paused) return;
            float dt = Time.deltaTime;

            switch (s.Phase)
            {
                case Phase.Tutorial:
                    // The shelf intro waits for a thumbs-up from everyone (or the researcher), see ServerBeginDemos.
                    if (s.TrayIntro) break;
                    if (s.AwaitingReady || s.AwaitingNext || m_Demo.Tick(dt)) break;
                    if (s.DemoTool + 1 < Tools.Count)
                    {
                        // Wait until everyone has read it and pressed NEXT.
                        s.AwaitingNext = true;
                        s.Votes = 0;
                        SetState(s);
                        SetCaption(Config.nextText, BoardLayout.ButtonPos[(int)BoardLayout.Button.Test] + new Vector2(0f, 0.06f));
                    }
                    else
                    {
                        m_Board.ServerClear();
                        GoalBoxes.Clear();
                        string end = Config.practiceAfterDemo ? Config.practiceReadyText : Config.tutorialEndText;
                        AddGoalBox(end);
                        SetCaption(end, BoardLayout.ButtonPos[(int)BoardLayout.Button.Test] + new Vector2(0f, 0.06f));
                        s.AwaitingReady = true;
                        s.DemoTool = -1;
                        s.Votes = 0;
                        SetState(s);
                    }
                    break;

                case Phase.Dealing:
                    m_Timer -= dt;
                    if (m_Timer > 0f) break;
                    s.Phase = Phase.Building;
                    SetState(s);
                    m_SinceProgress = 0f;
                    break;

                case Phase.Building:
                    m_SinceProgress += dt;
                    if (Config.hintsEnabled && m_SinceProgress >= Config.hintAfterSeconds) GiveHint();
                    break;

                case Phase.Testing:
                    m_Timer -= dt;
                    if (m_Timer <= 0f) FinishTest();
                    break;

                case Phase.Solved:
                    m_Timer -= dt;
                    if (m_Timer <= 0f) ServerStartPuzzle(s.Puzzle + 1);
                    break;
            }
        }

        /// <summary>Tutorial: on to the next tool demo (everyone pressed NEXT, or the researcher did).</summary>
        /// <summary>Tutorial: every headset shows this step with its demo hand before the host applies it.</summary>
        [Rpc(SendTo.Everyone)]
        void DemoGestureRpc(byte op, byte type, sbyte a, sbyte b, float value, bool flag)
        {
            var hand = GetComponent<DemoHand>();
            if (hand != null) hand.Play((DemoOp)op, (PartType)type, a, b, value, flag);
        }

        /// <summary>Tutorial: the shelf intro is done, the first tool demo starts (everyone gave a thumbs-up, or the researcher).</summary>
        public void ServerBeginDemos(string by = "researcher")
        {
            if (!IsServer) return;
            var s = State.Value;
            if (s.Phase != Phase.Tutorial || !s.TrayIntro) return;
            s.TrayIntro = false;
            s.Votes = 0;
            SetState(s);
            GoalBoxes.Clear();
            Write("tray_intro_end", "", by);
            StartDemo(0);
        }

        public void ServerNextDemo(string by = "researcher")
        {
            if (!IsServer) return;
            var s = State.Value;
            if (s.Phase != Phase.Tutorial || !s.AwaitingNext) return;
            s.AwaitingNext = false;
            s.Votes = 0;
            SetState(s);
            Write("demo_next", Config.ToolName((PartType)Mathf.Max(0, (int)s.DemoTool)), by);
            StartDemo(s.DemoTool + 1);
        }

        void StartDemo(int tool)
        {
            var page = Config.Page((PartType)tool);
            m_CaptionFocus = Vector2.zero;
            SetCaption("", m_CaptionFocus);
            var s = State.Value;
            s.DemoTool = (sbyte)tool;
            s.Input = page.demoInputVoltage;
            s.AwaitingReady = false;
            SetState(s);
            m_Board.Touch();
            m_Demo.Start(page.demo);
        }

        void FinishTest()
        {
            var s = State.Value;
            var solution = m_Board.Solution;
            string reading = solution.LoopClosed ? GameConfig.Num(Math.Round(solution.Output, 3)) : "open";

            double maxMilliamps = Puzzle?.maxMilliamps ?? 0;
            if (Goals.Solved(solution, m_Board.PartList, s.Target, s.Tolerance, s.RequireSwitch, maxMilliamps))
            {
                s.Phase = Phase.Solved;
                s.Votes = 0;
                SetState(s);
                m_Timer = Config.solvedSeconds;
                AddGoalBox("Solved!");
                Write("test_pass", "", $"output={reading};failed_tests={s.FailedTests}" +
                    (maxMilliamps > 0 ? $";battery_ma={GameConfig.Num(Math.Round(Math.Abs(solution.SourceAmps) * 1000, 2))}" : ""));
                return;
            }

            s.Phase = Phase.Building;
            s.Votes = 0;
            s.FailedTests = (byte)Math.Min(255, s.FailedTests + 1);
            s.LastTest = (float)solution.Output;
            s.LastTestValid = solution.LoopClosed;
            SetState(s);
            string why = solution.Short ? "short" : !solution.LoopClosed ? "open_loop"
                : !Goals.InRange(solution, s.Target, s.Tolerance) ? "out_of_range"
                : s.RequireSwitch && !Goals.SwitchInLoop(solution, m_Board.PartList) ? "switch_not_in_loop"
                : !Goals.AmmeterMeasuresBattery(solution, m_Board.PartList) ? "current_not_measured" : "current_too_high";
            if (why == "current_not_measured" && Math.Abs(solution.SourceAmps) * 1000.0 > maxMilliamps + 1e-6) why = "current_not_measured_and_too_high";
            // The output is right but the test failed on the current: name every problem, or the group fixes one and fails again.
            if (why.StartsWith("current_")) AddCurrentFailBoxes(solution, maxMilliamps);
            Write("test_fail", "", $"output={reading};reason={why}" +
                (maxMilliamps > 0 ? $";battery_ma={GameConfig.Num(Math.Round(Math.Abs(solution.SourceAmps) * 1000, 2))}" : ""));
        }

        /// <summary>
        /// Why a test with the right output failed on the current. Names every problem: in a try-out (7 Dec) the ammeter sat on
        /// one of two parallel paths and the current was too high as well, but only the first was said.
        /// </summary>
        void AddCurrentFailBoxes(Solution solution, double maxMilliamps)
        {
            var parts = m_Board.PartList;
            bool measured = Goals.AmmeterMeasuresBattery(solution, parts);
            bool tooHigh = Math.Abs(solution.SourceAmps) * 1000.0 > maxMilliamps + 1e-6;
            bool anyAmmeter = false;
            for (int i = 0; i < parts.Count; i++) if (parts[i].Type == PartType.Ammeter) anyAmmeter = true;

            // One box per problem: a goal box holds at most 160 characters.
            if (!measured)
                AddGoalBox(anyAmmeter
                    ? "Test: the output is right, but the ammeter sees only part of the current. Put it where all of it passes, like right after IN+."
                    : "Test: the output is right, but no ammeter measures the current. Put one where all of it passes, like right after IN+.");
            if (tooHigh)
                AddGoalBox($"Test: the battery gives {GameConfig.Amps(solution.SourceAmps)}, more than {GameConfig.Num(maxMilliamps)} mA. " +
                           "Bigger resistors let less current through.");
        }

        /// <summary>Called by the board after every accepted change.</summary>
        public void ServerCircuitChanged(bool electrical)
        {
            if (!IsServer) return;
            var s = State.Value;
            if (s.Phase != Phase.Building) return;
            if (electrical)
            {
                m_LastChangeAt = Time.unscaledTime;
                m_ChangesSinceTest++;
            }

            // A thumbs-up is for the circuit as it was. If the circuit changes, ask again.
            if (electrical && s.Votes != 0) { s.Votes = 0; SetState(s); }

            var puzzle = Puzzle;
            if (puzzle == null) return;
            var solution = m_Board.Solution;
            for (int i = 0; i < puzzle.milestones.Count && i < 30; i++)
            {
                if ((m_MilestoneMask & (1 << i)) != 0) continue;
                var m = puzzle.milestones[i];
                if (!Goals.Reached(m.kind, solution, m_Board.PartList, s.Target, s.Tolerance)) continue;
                m_MilestoneMask |= 1 << i;
                m_SinceProgress = 0f;
                AddGoalBox(GameConfig.Fill(m.text, s.Input, s.Target, s.Tolerance, solution.Output, puzzle.maxMilliamps));
                Write("milestone", "", m.kind.ToString());
            }
        }

        void GiveHint()
        {
            m_SinceProgress = 0f;
            var puzzle = Puzzle;
            var session = SessionManager.Instance;
            if (puzzle == null || session == null) return;
            while (m_HintsGiven < puzzle.hints.Count)
            {
                var hint = puzzle.hints[m_HintsGiven++];
                if (!session.TryFindHolder(hint.tool, out var holder)) continue;
                HintRpc(hint.text, RpcTarget.Single(holder.ClientId, RpcTargetUse.Temp));
                InteractionLog.Instance?.ServerWriteAs(holder.Code, "hint_shown", Config.ToolName(hint.tool), "", hint.text);
                return;
            }
        }

        void OnRosterChanged()
        {
            var phase = State.Value.Phase;
            if (phase == Phase.Dealing || phase == Phase.Building) ServerRedeal();
            else if (phase == Phase.Practice)
            {
                // Someone joined or left: deal puzzle 1's tools again; everyone practises their (new) tools.
                var s = State.Value;
                s.Votes = 0;
                s.Round++;
                SetState(s);
                Deal("redeal", Config.puzzles.Count > 0 ? Config.puzzles[0] : null);
            }
            else if (State.Value.Votes != 0)
            {
                var s = State.Value;
                s.Votes = 0;
                SetState(s);
            }
        }

        void Deal(string action, PuzzleConfig forPuzzle = null)
        {
            var puzzle = forPuzzle ?? Puzzle;
            var session = SessionManager.Instance;
            if (puzzle == null || session == null) return;
            string summary = session.ServerDeal(Tools.Mask(puzzle.toolsNeeded), Tools.Mask(puzzle.extraTools));
            Write(action, "", summary);
        }

        void AddGoalBox(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (text.Length > 160) text = text.Substring(0, 160);
            if (GoalBoxes.Count >= 6) GoalBoxes.RemoveAt(1 < GoalBoxes.Count ? 1 : 0);
            GoalBoxes.Add(new FixedString512Bytes(text));
        }

        void SetState(RoundState s)
        {
            bool inputChanged = !s.Input.Equals(State.Value.Input);
            State.Value = s;
            if (inputChanged) m_Board.Touch();
        }

        void Write(string action, string tool = "", string value = "") =>
            InteractionLog.Instance?.ServerWriteAs("R", action, tool, "", value);
    }
}
