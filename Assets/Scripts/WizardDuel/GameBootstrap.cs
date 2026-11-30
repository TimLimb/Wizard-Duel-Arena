using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace WizardDuel
{
    /// <summary>Builds the whole 2D game at runtime: board, pieces, screens, HUD and turn flow.
    /// Placeholder art is generated (squares / circles / capsules). Drop a Sprite named e.g.
    /// "wizard_player" into Assets/Resources/Sprites/ to replace one.</summary>
    public class GameBootstrap : MonoBehaviour
    {
        enum Scr { Splash, Title, Help, Levels, Duel, Victory, Defeat, Scores, Credits }
        enum Phase { PlayerInput, Busy, GameOver }

        // ---- level / difficulty table ----
        static readonly string[] LevelNames = { "Apprentice", "Adept", "Archmage" };
        static readonly int[] Depth = { 1, 3, 5 };
        static readonly double[] Blunder = { 0.3, 0.1, 0.0 };
        static readonly int[] RivalImpCap = { 0, 1, 2 };
        static readonly int[] RivalHp = { 8, 10, 12 };
        static readonly float[] Mult = { 1f, 1.5f, 2f };
        static readonly int[][] Pillars = { new int[0], new[] { 2, 3, 5, 4 }, new[] { 2, 3, 5, 4, 1, 5, 6, 2 } };
        const int N = BoardState.N;

        // ---- colours ----
        static readonly Color ColTileA = new Color(0.22f, 0.21f, 0.29f), ColTileB = new Color(0.27f, 0.26f, 0.35f);
        static readonly Color ColPlayer = new Color(0.25f, 0.55f, 1f), ColRival = new Color(0.95f, 0.3f, 0.25f);
        static readonly Color ColImpP = new Color(0.45f, 0.85f, 1f), ColImpR = new Color(1f, 0.6f, 0.2f);
        static readonly Color ColWall = new Color(0.78f, 0.8f, 0.88f), ColPillar = new Color(0.55f, 0.43f, 0.3f);
        static readonly Color ColFire = new Color(1f, 0.55f, 0.1f), ColBlink = new Color(0.75f, 0.4f, 1f), ColSummon = new Color(0.3f, 1f, 0.8f);
        static readonly Color Gold = new Color(1f, 0.85f, 0.35f);

        // ---- state ----
        Scr scr = Scr.Splash; float scrTime; bool paused;
        Phase phase; ActType selected = ActType.Move;
        int level, gameId, cleared;
        BoardState board; MinimaxAI ai;
        readonly List<string> log = new List<string>();
        readonly List<GameAction> legal = new List<GameAction>();
        readonly int[] dirAt = new int[N * N];
        int hoverTile = -1; bool rivalThinking;
        int lastScore; bool lastWon, newHigh; string resultTitle = "";
        Vector2 rawMouse;

        // ---- visuals ----
        Camera cam; Transform world, fxRoot;
        readonly SpriteRenderer[] hiR = new SpriteRenderer[N * N];
        readonly Color[] hiCol = new Color[N * N];
        readonly GameObject[] wallObj = new GameObject[N * N];
        readonly Transform[] wiz = new Transform[2];
        readonly Dictionary<int, Transform> impObj = new Dictionary<int, Transform>();
        readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>();

        // =====================================================================
        void Start()
        {
            Application.targetFrameRate = 60;
            if (AudioManager.I == null) gameObject.AddComponent<AudioManager>();
            cleared = PlayerPrefs.GetInt("wda_cleared", 0);
            SetupCamera();
            EnsureLight();
            BuildSprites();
            BuildBoard();
            NewBoard(0);
            SyncVisuals();
            SnapPieces();
            Go(Scr.Splash);
        }

        void SetupCamera()
        {
            cam = Camera.main;
            if (cam == null) { var go = new GameObject("Main Camera"); go.tag = "MainCamera"; cam = go.AddComponent<Camera>(); }
            cam.orthographic = true;
            cam.orthographicSize = 5.2f;
            cam.transform.position = new Vector3(3.5f, 3.5f, -10f);
            cam.transform.rotation = Quaternion.identity;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.07f, 0.05f, 0.11f);
        }

        void EnsureLight()
        {
            foreach (var l in FindObjectsByType<Light2D>())
                if (l.lightType == Light2D.LightType.Global) return;
            var go = new GameObject("Global Light 2D");
            var light = go.AddComponent<Light2D>();
            light.lightType = Light2D.LightType.Global;
            light.intensity = 1f;
        }

        // ---------------------------------------------------------------- sprites
        void BuildSprites()
        {
            sprites["square"] = MakeSprite(0);
            sprites["circle"] = MakeSprite(1);
            sprites["capsule"] = MakeSprite(2);
        }

        Sprite Spr(string resName, string fallback)
        {
            var s = Resources.Load<Sprite>("Sprites/" + resName);
            return s != null ? s : sprites[fallback];
        }

        static Sprite MakeSprite(int kind)
        {
            const int S = 64;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float u = (x + 0.5f) / S * 2f - 1f, v = (y + 0.5f) / S * 2f - 1f, d;
                    if (kind == 0)
                    {   // rounded square
                        float qx = Mathf.Abs(u) - 0.78f, qy = Mathf.Abs(v) - 0.78f;
                        d = new Vector2(Mathf.Max(qx, 0), Mathf.Max(qy, 0)).magnitude + Mathf.Min(Mathf.Max(qx, qy), 0) - 0.16f;
                    }
                    else if (kind == 1) d = new Vector2(u, v).magnitude - 0.94f;            // circle
                    else { float py = Mathf.Clamp(v, -0.5f, 0.5f); d = new Vector2(u, v - py).magnitude - 0.44f; } // capsule
                    float a = Mathf.Clamp01(0.5f - d * S * 0.5f);
                    float shade = d > -0.12f ? 0.72f : (1f - Mathf.Max(0, -v) * 0.12f); // darker rim = outline
                    byte c = (byte)(255 * shade);
                    px[y * S + x] = new Color32(c, c, c, (byte)(255 * a));
                }
            tex.SetPixels32(px); tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), S);
        }

        SpriteRenderer Quad(string name, Transform parent, Sprite sp, Color c, Vector3 pos, Vector2 scale, int order)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = new Vector3(scale.x, scale.y, 1);
            var r = go.AddComponent<SpriteRenderer>();
            r.sprite = sp; r.color = c; r.sortingOrder = order;
            return r;
        }

        static Vector3 P(int x, int y) => new Vector3(x, y, 0);

        // ---------------------------------------------------------------- board
        void BuildBoard()
        {
            world = new GameObject("Arena").transform;
            fxRoot = new GameObject("FX").transform;
            var sq = sprites["square"];
            Quad("Frame", world, sq, new Color(0.12f, 0.1f, 0.17f), new Vector3(3.5f, 3.5f), new Vector2(8.6f, 8.6f), -1);
            var tileSp = Spr("tile", "square");
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    Quad($"Tile {x},{y}", world, tileSp, (x + y) % 2 == 0 ? ColTileA : ColTileB, P(x, y), new Vector2(0.97f, 0.97f), 0);
                    var h = Quad($"Hi {x},{y}", world, sq, Color.clear, P(x, y), new Vector2(0.9f, 0.9f), 1);
                    h.enabled = false;
                    hiR[y * N + x] = h;
                }
            wiz[0] = MakeWizard(0);
            wiz[1] = MakeWizard(1);
        }

        Transform MakeWizard(int side)
        {
            var root = new GameObject(side == 0 ? "Wizard_Player" : "Wizard_Rival").transform;
            root.SetParent(world, false);
            var custom = Resources.Load<Sprite>("Sprites/" + (side == 0 ? "wizard_player" : "wizard_rival"));
            if (custom != null) { Quad("Body", root, custom, Color.white, Vector3.zero, Vector2.one * 0.9f, 4); return root; }
            Color c = side == 0 ? ColPlayer : ColRival;
            var body = Quad("Body", root, sprites["capsule"], c, Vector3.zero, new Vector2(0.75f, 0.95f), 4).transform;
            Quad("Head", body, sprites["circle"], new Color(1f, 0.85f, 0.7f), new Vector3(0, 0.22f), new Vector2(0.38f, 0.3f), 5);
            Quad("Hat", body, sprites["square"], c * 0.6f + Color.black * 0.4f, new Vector3(0, 0.42f), new Vector2(0.55f, 0.16f), 6);
            Quad("Orb", body, sprites["circle"], side == 0 ? new Color(0.6f, 0.95f, 1f) : new Color(1f, 0.85f, 0.3f), new Vector3(0.42f, -0.05f), new Vector2(0.22f, 0.18f), 6);
            return root;
        }

        Transform MakeImp(int owner)
        {
            var root = new GameObject(owner == 0 ? "Imp_Player" : "Imp_Rival").transform;
            root.SetParent(world, false);
            var custom = Resources.Load<Sprite>("Sprites/" + (owner == 0 ? "imp_player" : "imp_rival"));
            if (custom != null) { Quad("Body", root, custom, Color.white, Vector3.zero, Vector2.one * 0.6f, 3); return root; }
            Color c = owner == 0 ? ColImpP : ColImpR;
            Quad("Body", root, sprites["circle"], c, Vector3.zero, new Vector2(0.5f, 0.5f), 3);
            Quad("EyeL", root, sprites["circle"], Color.white, new Vector3(-0.09f, 0.05f), new Vector2(0.1f, 0.1f), 4);
            Quad("EyeR", root, sprites["circle"], Color.white, new Vector3(0.09f, 0.05f), new Vector2(0.1f, 0.1f), 4);
            return root;
        }

        GameObject MakeWall(bool pillar, int idx)
        {
            var r = Quad(pillar ? "Pillar" : "Wall", world, Spr(pillar ? "pillar" : "wall", "square"),
                pillar ? ColPillar : ColWall, P(idx % N, idx / N), new Vector2(0.85f, 0.85f), 2);
            return r.gameObject;
        }

        void NewBoard(int lv)
        {
            board = new BoardState();
            board.rivalName = LevelNames[lv];
            board.hp[0] = board.maxHp[0] = 10;
            board.hp[1] = board.maxHp[1] = RivalHp[lv];
            board.mana[0] = board.mana[1] = 3;
            board.wx[0] = 3; board.wy[0] = 0;
            board.wx[1] = 4; board.wy[1] = 7;
            board.impCap[0] = 2; board.impCap[1] = RivalImpCap[lv];
            var p = Pillars[lv];
            for (int i = 0; i < p.Length; i += 2) board.walls[p[i + 1] * N + p[i]] = BoardState.Pillar;
        }

        void ClearPieces()
        {
            foreach (var t in impObj.Values) if (t) Destroy(t.gameObject);
            impObj.Clear();
            for (int i = 0; i < wallObj.Length; i++) if (wallObj[i]) { Destroy(wallObj[i]); wallObj[i] = null; }
            foreach (Transform t in fxRoot) Destroy(t.gameObject);
        }

        void SyncVisuals()
        {
            var alive = new HashSet<int>();
            foreach (var i in board.imps)
            {
                alive.Add(i.id);
                if (!impObj.ContainsKey(i.id)) { var t = MakeImp(i.owner); t.position = P(i.x, i.y); impObj[i.id] = t; }
            }
            var dead = new List<int>();
            foreach (var kv in impObj) if (!alive.Contains(kv.Key)) dead.Add(kv.Key);
            foreach (var id in dead)
            {
                Flash(impObj[id].position, Color.gray, 0.8f);
                Destroy(impObj[id].gameObject);
                impObj.Remove(id);
            }
            for (int i = 0; i < N * N; i++)
            {
                int w = board.walls[i];
                if (w > 0)
                {
                    if (!wallObj[i]) wallObj[i] = MakeWall(w >= BoardState.Pillar, i);
                    if (w < BoardState.Pillar) { float s = 0.5f + 0.13f * w; wallObj[i].transform.localScale = new Vector3(s, s, 1); }
                }
                else if (wallObj[i]) { Destroy(wallObj[i]); wallObj[i] = null; }
            }
        }

        void SnapPieces()
        {
            for (int s = 0; s < 2; s++) wiz[s].position = P(board.wx[s], board.wy[s]);
            foreach (var i in board.imps) if (impObj.TryGetValue(i.id, out var t)) t.position = P(i.x, i.y);
        }

        // =====================================================================
        /// <summary>Zoom the camera so the board always fits between the HUD side panels,
        /// whatever the window shape (e.g. the 16:10 web player or a narrow browser window).</summary>
        void FitCamera()
        {
            if (cam == null || Screen.height <= 0) return;
            float middle = Mathf.Max(200f, W - 680f);          // virtual px between the two 340 px panels
            float needed = 9.0f * 720f / (2f * middle);          // 9 world units = board frame + breathing room
            cam.orthographicSize = Mathf.Max(5.2f, needed);
        }

        void Update()
        {
            FitCamera();
            float dt = Time.deltaTime, t = Time.unscaledTime;
            if (board != null)
            {
                for (int s = 0; s < 2; s++)
                {
                    wiz[s].position = Vector3.MoveTowards(wiz[s].position, P(board.wx[s], board.wy[s]), 8f * dt);
                    var body = wiz[s].Find("Body");
                    if (body) body.localPosition = new Vector3(0, Mathf.Sin(t * 3f + s * 1.7f) * 0.04f, 0);
                }
                foreach (var i in board.imps)
                    if (impObj.TryGetValue(i.id, out var tr))
                    {
                        tr.position = Vector3.MoveTowards(tr.position, P(i.x, i.y), 6f * dt);
                        tr.localScale = Vector3.one * (1f + Mathf.Sin(t * 6f + i.id) * 0.06f);
                    }
            }
            for (int i = 0; i < N * N; i++)
                if (hiR[i].enabled)
                {
                    var c = hiCol[i];
                    c.a = i == hoverTile ? 0.75f : 0.32f + Mathf.Sin(t * 4f) * 0.06f;
                    hiR[i].color = c;
                }
            if (scr == Scr.Splash && t - scrTime > 3f) Go(Scr.Title);
        }

        void Go(Scr s)
        {
            scr = s; scrTime = Time.unscaledTime;
            var am = AudioManager.I;
            if (s == Scr.Duel) am.PlayMusic("duel");
            else if (s == Scr.Victory || s == Scr.Defeat) am.StopMusic();
            else am.PlayMusic("menu");
            RefreshHighlights();
        }

        void Sfx(string n) => AudioManager.I.Play(n);

        void AddLog(string s) { log.Add(s); if (log.Count > 50) log.RemoveAt(0); }

        // ---------------------------------------------------------------- game flow
        void StartLevel(int lv)
        {
            StopAllCoroutines();
            gameId++;
            paused = false; Time.timeScale = 1f;
            level = lv;
            NewBoard(lv);
            ClearPieces();
            SyncVisuals();
            SnapPieces();
            ai = new MinimaxAI { maxDepth = Depth[lv], blunder = Blunder[lv] };
            log.Clear();
            AddLog($"Level {lv + 1}: The {LevelNames[lv]} challenges you to a duel!");
            selected = ActType.Move;
            phase = Phase.PlayerInput;
            rivalThinking = false;
            Go(Scr.Duel);
        }

#if UNITY_EDITOR
        /// <summary>Editor-only: stage screens for slide screenshots. 0 = mid-duel, 1 = title, 2 = levels, 3 = victory.</summary>
        public void DebugShowcase(int which)
        {
            if (which == 1) { Go(Scr.Title); return; }
            if (which == 2) { Go(Scr.Levels); return; }
            StartLevel(2);
            board.wx[0] = 1; board.wy[0] = 1; board.wx[1] = 5; board.wy[1] = 5;
            board.hp[0] = 7; board.hp[1] = 8; board.mana[0] = 4; board.mana[1] = 3; board.turn = 9;
            board.walls[3 * N + 0] = 2;
            board.imps.Add(new ImpData { id = board.nextImpId++, x = 6, y = 6, hp = 3, owner = 0, mode = ImpMode.Attack });
            board.imps.Add(new ImpData { id = board.nextImpId++, x = 4, y = 3, hp = 1, owner = 0, mode = ImpMode.Flee });
            board.imps.Add(new ImpData { id = board.nextImpId++, x = 2, y = 4, hp = 3, owner = 1, mode = ImpMode.Seek });
            log.Clear();
            foreach (var s in new[] {
                "Level 3: The Archmage challenges you to a duel!", "You summoned an imp!", "The Archmage raised a stone wall.",
                "Your fireball smashed a wall.", "The Archmage summoned an imp!", "Your imp clawed the Archmage!",
                "The Archmage's fireball scorched your imp (1 HP left).", "Your imp clawed the Archmage!", "You summoned an imp!",
                "The Archmage's fireball hit you for 3!", "Your imp clawed the Archmage!" }) AddLog(s);
            ClearPieces(); SyncVisuals(); SnapPieces();
            selected = ActType.Fireball; RefreshHighlights();
            if (which == 3)
            {
                board.hp[1] = 0; phase = Phase.GameOver; lastWon = true; resultTitle = "VICTORY!";
                lastScore = ComputeScore(true); newHigh = true;
                RefreshHighlights(); Go(Scr.Victory);
            }
        }
#endif

        void RefreshHighlights()
        {
            for (int i = 0; i < N * N; i++) { hiR[i].enabled = false; dirAt[i] = 0; }
            if (scr != Scr.Duel || phase != Phase.PlayerInput || board == null) return;
            board.LegalActions(0, legal);
            Color c = selected == ActType.Fireball ? ColFire : selected == ActType.Wall ? ColWall :
                      selected == ActType.Blink ? ColBlink : selected == ActType.Summon ? ColSummon : new Color(0.3f, 1f, 0.4f);
            foreach (var a in legal)
            {
                if (a.type != selected) continue;
                if (a.type == ActType.Fireball)
                {
                    int d = 0;
                    while (BoardState.DX[d] != a.x || BoardState.DY[d] != a.y) d++;
                    int x = board.wx[0] + a.x, y = board.wy[0] + a.y;
                    while (BoardState.In(x, y))
                    {
                        int i = y * N + x;
                        hiR[i].enabled = true; hiCol[i] = c; hiR[i].color = new Color(c.r, c.g, c.b, 0.35f); dirAt[i] = d + 1;
                        if (board.Occupied(x, y)) break;
                        x += a.x; y += a.y;
                    }
                }
                else
                {
                    int i = a.y * N + a.x;
                    hiR[i].enabled = true; hiCol[i] = c; hiR[i].color = new Color(c.r, c.g, c.b, 0.35f);
                }
            }
        }

        void Select(ActType t)
        {
            if (scr != Scr.Duel || phase != Phase.PlayerInput || paused) return;
            if (t == ActType.Pass) { DoPlayer(new GameAction(ActType.Pass, 0, 0)); return; }
            if (t != ActType.Move && selected != t)
            {
                int cost = GameAction.Cost[(int)t];
                if (board.mana[0] < cost) { Sfx("error"); AddLog($"Not enough mana for {SpellName(t)} (needs {cost})."); return; }
                if (t == ActType.Summon && board.ImpCount(0) >= board.impCap[0]) { Sfx("error"); AddLog("You already command 2 imps."); return; }
            }
            selected = (selected == t) ? ActType.Move : t;
            Sfx("click");
            RefreshHighlights();
        }

        static string SpellName(ActType t) =>
            t == ActType.Wall ? "Stone Wall" : t == ActType.Summon ? "Summon Imp" : t.ToString();

        void ClickTile(int t)
        {
            if (phase != Phase.PlayerInput || paused) return;
            int x = t % N, y = t / N;
            if (selected == ActType.Fireball)
            {
                if (dirAt[t] > 0) { int d = dirAt[t] - 1; DoPlayer(new GameAction(ActType.Fireball, BoardState.DX[d], BoardState.DY[d])); }
                else Sfx("error");
                return;
            }
            foreach (var a in legal)
                if (a.type == selected && a.x == x && a.y == y) { DoPlayer(a); return; }
            Sfx("error");
        }

        void DoPlayer(GameAction a) => StartCoroutine(TurnRoutine(a));

        IEnumerator TurnRoutine(GameAction a)
        {
            int id = gameId;
            phase = Phase.Busy; selected = ActType.Move; RefreshHighlights();
            var fx = new List<FxEvent>();

            board.Apply(0, a, fx, log);
            yield return PlayFx(fx);
            if (id != gameId) yield break;
            if (board.IsOver) { EndGame(); yield break; }

            // rival thinks on a worker thread
            rivalThinking = true;
            var snap = board.Clone();
            var brain = ai;
            GameAction ra = new GameAction(ActType.Pass, 0, 0);
#if UNITY_WEBGL && !UNITY_EDITOR
            // WebGL has no worker threads: show "thinking" for a moment, then search on the main thread.
            float t0 = Time.time;
            while (Time.time - t0 < 0.35f) yield return null;
            try { ra = brain.Choose(snap); } catch (System.Exception ex) { Debug.LogException(ex); }
#else
            var task = Task.Run(() => brain.Choose(snap));
            float t0 = Time.time;
            while (!task.IsCompleted || Time.time - t0 < 0.5f) yield return null;
            if (task.IsFaulted) Debug.LogException(task.Exception); else ra = task.Result;
#endif
            rivalThinking = false;
            if (id != gameId) yield break;

            fx.Clear();
            board.Apply(1, ra, fx, log);
            yield return PlayFx(fx);
            if (id != gameId) yield break;
            if (board.IsOver) { EndGame(); yield break; }

            fx.Clear();
            board.EndRound(true, fx, log);
            yield return PlayFx(fx);
            if (id != gameId) yield break;
            while (log.Count > 50) log.RemoveAt(0);
            if (board.IsOver) { EndGame(); yield break; }

            phase = Phase.PlayerInput;
            RefreshHighlights();
        }

        void EndGame()
        {
            phase = Phase.GameOver;
            int w = board.Winner;
            lastWon = w == 0;
            lastScore = ComputeScore(lastWon);
            newHigh = SaveScore(lastScore, lastWon);
            if (lastWon)
            {
                cleared |= 1 << level;
                PlayerPrefs.SetInt("wda_cleared", cleared); PlayerPrefs.Save();
                resultTitle = "VICTORY!";
                Go(Scr.Victory); Sfx("victory");
            }
            else
            {
                resultTitle = w == -1 ? "DRAW" : "DEFEAT";
                Go(Scr.Defeat); Sfx("defeat");
            }
        }

        int ComputeScore(bool won)
        {
            float m = Mult[level];
            if (won) return Mathf.RoundToInt((100 * board.hp[0] + 50 * board.ImpCount(0) + 10 * Mathf.Max(0, BoardState.MaxTurns - board.turn)) * m);
            return Mathf.RoundToInt(25 * (board.maxHp[1] - board.hp[1]) * m); // consolation: damage dealt
        }

        static List<string> LoadScores()
        {
            var s = PlayerPrefs.GetString("wda_scores", "");
            return s.Length == 0 ? new List<string>() : new List<string>(s.Split(';'));
        }

        static int ScoreOf(string e) { int.TryParse(e.Split('|')[0], out int v); return v; }

        bool SaveScore(int sc, bool won)
        {
            var list = LoadScores();
            string entry = $"{sc}|{LevelNames[level]}|{(won ? "Victory" : "Defeat")}";
            int best = list.Count > 0 ? ScoreOf(list[0]) : 0;
            list.Add(entry);
            list.Sort((a, b) => ScoreOf(b).CompareTo(ScoreOf(a)));
            if (list.Count > 5) list.RemoveRange(5, list.Count - 5);
            PlayerPrefs.SetString("wda_scores", string.Join(";", list)); PlayerPrefs.Save();
            return sc > best;
        }

        // ---------------------------------------------------------------- FX
        IEnumerator PlayFx(List<FxEvent> fx)
        {
            foreach (var e in fx)
            {
                Vector3 a = P(e.fx, e.fy), b = P(e.tx, e.ty);
                switch (e.type)
                {
                    case FxType.Move: Sfx("move"); yield return new WaitForSeconds(0.18f); break;
                    case FxType.Fireball:
                        Sfx("fireball");
                        yield return Projectile(a, b);
                        Sfx("hit"); Flash(b, ColFire, 1.4f); SyncVisuals();
                        yield return new WaitForSeconds(0.15f);
                        break;
                    case FxType.Wall: Sfx("wall"); SyncVisuals(); Flash(b, ColWall, 1f); yield return new WaitForSeconds(0.2f); break;
                    case FxType.Blink: Sfx("blink"); Flash(a, ColBlink, 1f); SnapPieces(); Flash(b, ColBlink, 1f); yield return new WaitForSeconds(0.25f); break;
                    case FxType.Summon: Sfx("summon"); SyncVisuals(); Flash(b, ColSummon, 1f); yield return new WaitForSeconds(0.25f); break;
                    case FxType.ImpMove: SyncVisuals(); yield return new WaitForSeconds(0.08f); break;
                    case FxType.ImpAttack: Sfx("claw"); Flash(b, Color.red, 0.7f); SyncVisuals(); yield return new WaitForSeconds(0.22f); break;
                }
            }
            SyncVisuals();
            yield return new WaitForSeconds(0.1f);
        }

        IEnumerator Projectile(Vector3 a, Vector3 b)
        {
            var r = Quad("Fireball", fxRoot, Spr("fireball", "circle"), ColFire, a, new Vector2(0.38f, 0.38f), 8);
            var core = Quad("Core", r.transform, sprites["circle"], new Color(1f, 0.95f, 0.6f), Vector3.zero, new Vector2(0.5f, 0.5f), 9);
            float dist = Vector3.Distance(a, b);
            float dur = Mathf.Max(0.12f, dist / 14f), t = 0;
            while (t < dur)
            {
                t += Time.deltaTime;
                r.transform.position = Vector3.Lerp(a, b, t / dur);
                if (Random.value < 0.6f) Flash(r.transform.position, new Color(1f, 0.4f, 0.1f, 0.6f), 0.35f);
                yield return null;
            }
            Destroy(r.gameObject);
        }

        void Flash(Vector3 pos, Color c, float size) => StartCoroutine(FlashRoutine(pos, c, size));

        IEnumerator FlashRoutine(Vector3 pos, Color c, float size)
        {
            var r = Quad("Flash", fxRoot, sprites["circle"], c, pos, Vector2.one * 0.2f, 7);
            float t = 0, dur = 0.35f;
            while (t < dur && r)
            {
                t += Time.deltaTime;
                float k = t / dur;
                r.transform.localScale = Vector3.one * Mathf.Lerp(0.2f, size, k);
                var cc = c; cc.a = c.a * (1 - k); r.color = cc;
                yield return null;
            }
            if (r) Destroy(r.gameObject);
        }

        // =====================================================================
        // UI (deliberately unpolished IMGUI for the alpha)
        GUIStyle sTitle, sH1, sH2, sLabel, sSmall, sBtn, sBtnSel, sWorld, sCenter, sLog;
        float S => Screen.height / 720f;
        float W => Screen.width / S;

        void EnsureStyles()
        {
            if (sTitle != null) return;
            sTitle = new GUIStyle(GUI.skin.label) { fontSize = 64, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            sTitle.normal.textColor = Gold;
            sH1 = new GUIStyle(sTitle) { fontSize = 40 };
            sH2 = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold };
            sH2.normal.textColor = Gold;
            sLabel = new GUIStyle(GUI.skin.label) { fontSize = 18, wordWrap = true };
            sLabel.normal.textColor = Color.white;
            sSmall = new GUIStyle(sLabel) { fontSize = 15 };
            sCenter = new GUIStyle(sLabel) { alignment = TextAnchor.MiddleCenter };
            sLog = new GUIStyle(sSmall) { richText = true };
            sBtn = new GUIStyle(GUI.skin.button) { fontSize = 20, wordWrap = true };
            sBtnSel = new GUIStyle(sBtn);
            sBtnSel.normal.textColor = sBtnSel.hover.textColor = Gold;
            sBtnSel.fontStyle = FontStyle.Bold;
            sWorld = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            sWorld.normal.textColor = Color.white;
        }

        static void Rect(Rect r, Color c)
        {
            var old = GUI.color; GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        void Dim(float a) => Rect(new Rect(0, 0, W, 720), new Color(0, 0, 0, a));

        bool Btn(Rect r, string text, GUIStyle st = null)
        {
            bool b = GUI.Button(r, text, st ?? sBtn);
            if (b) Sfx("click");
            return b;
        }

        int ScreenToTile(Vector2 gui)
        {
            if (cam == null) return -1;
            var w = cam.ScreenToWorldPoint(new Vector3(gui.x, Screen.height - gui.y, 10f));
            int x = Mathf.RoundToInt(w.x), y = Mathf.RoundToInt(w.y);
            return BoardState.In(x, y) ? y * N + x : -1;
        }

        void OnGUI()
        {
            EnsureStyles();
            var e = Event.current;
            rawMouse = e.mousePosition; // screen pixels (identity matrix)
            if (e.type == EventType.Repaint || e.type == EventType.MouseMove) hoverTile = scr == Scr.Duel ? ScreenToTile(rawMouse) : -1;

            if (scr == Scr.Duel) DrawWorldLabels();
            if (scr == Scr.Duel) HandleDuelKeys(e);

            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(S, S, 1));
            switch (scr)
            {
                case Scr.Splash: DrawSplash(e); break;
                case Scr.Title: DrawTitle(); break;
                case Scr.Help: DrawHelp(); break;
                case Scr.Levels: DrawLevels(); break;
                case Scr.Duel: DrawHud(); if (paused) DrawPause(); break;
                case Scr.Victory:
                case Scr.Defeat: DrawHud(); DrawResult(); break;
                case Scr.Scores: DrawScores(); break;
                case Scr.Credits: DrawCredits(); break;
            }
            GUI.matrix = Matrix4x4.identity;

            // a click nobody's button consumed -> board
            if (scr == Scr.Duel && !paused && e.type == EventType.MouseDown)
            {
                float vx = rawMouse.x / S;
                if (vx > 340 && vx < W - 340)
                {
                    int t = ScreenToTile(rawMouse);
                    if (e.button == 0 && t >= 0) { ClickTile(t); e.Use(); }
                    else if (e.button == 1) { selected = ActType.Move; RefreshHighlights(); e.Use(); }
                }
            }
        }

        void HandleDuelKeys(Event e)
        {
            if (e.type != EventType.KeyDown) return;
            switch (e.keyCode)
            {
                case KeyCode.Escape:
                    if (!paused && selected != ActType.Move && phase == Phase.PlayerInput) { selected = ActType.Move; RefreshHighlights(); }
                    else { paused = !paused; Time.timeScale = paused ? 0f : 1f; Sfx("click"); }
                    break;
                case KeyCode.Alpha1: case KeyCode.Keypad1: Select(ActType.Fireball); break;
                case KeyCode.Alpha2: case KeyCode.Keypad2: Select(ActType.Wall); break;
                case KeyCode.Alpha3: case KeyCode.Keypad3: Select(ActType.Blink); break;
                case KeyCode.Alpha4: case KeyCode.Keypad4: Select(ActType.Summon); break;
                case KeyCode.M: Select(ActType.Move); break;
                case KeyCode.Space: Select(ActType.Pass); break;
                default: return;
            }
            e.Use();
        }

        void DrawWorldLabels()
        {
            sWorld.fontSize = Mathf.RoundToInt(15 * S);
            for (int s = 0; s < 2; s++)
            {
                string txt = $"{board.hp[s]} HP";
                if (s == 1 && rivalThinking) txt = "thinking" + new string('.', 1 + (int)(Time.time * 3) % 3);
                WorldLabel(wiz[s].position + new Vector3(0, 0.62f), txt, s == 0 ? ColImpP : ColImpR);
            }
            foreach (var i in board.imps)
                if (impObj.TryGetValue(i.id, out var t))
                    WorldLabel(t.position + new Vector3(0, 0.42f), $"{i.mode} {i.hp}", Color.white);
        }

        void WorldLabel(Vector3 world, string text, Color c)
        {
            var p = cam.WorldToScreenPoint(world);
            var r = new Rect(p.x - 80 * S, Screen.height - p.y - 12 * S, 160 * S, 24 * S);
            var sh = new Rect(r.x + 1.5f * S, r.y + 1.5f * S, r.width, r.height);
            sWorld.normal.textColor = Color.black; GUI.Label(sh, text, sWorld);
            sWorld.normal.textColor = c; GUI.Label(r, text, sWorld);
        }

        // ---------------------------------------------------------------- screens
        void DrawSplash(Event e)
        {
            float t = Time.unscaledTime - scrTime;
            Dim(1f);
            var c = GUI.color;
            GUI.color = new Color(1, 1, 1, Mathf.Clamp01(t * 1.5f));
            GUI.Label(new Rect(0, 250, W, 40), "CS 481  -  presents", sCenter);
            GUI.color = new Color(1, 1, 1, Mathf.Clamp01(t * 1.5f - 1f));
            GUI.Label(new Rect(0, 300, W, 90), "WIZARD DUEL ARENA", sTitle);
            GUI.color = new Color(1, 1, 1, 0.5f);
            GUI.Label(new Rect(0, 640, W, 30), "click to skip", sCenter);
            GUI.color = c;
            if (e.type == EventType.MouseDown || e.type == EventType.KeyDown) { Go(Scr.Title); e.Use(); }
        }

        void DrawTitle()
        {
            Dim(0.6f);
            GUI.Label(new Rect(0, 100, W, 90), "WIZARD DUEL ARENA", sTitle);
            GUI.Label(new Rect(0, 185, W, 30), "chess with fireballs   -   ALPHA BUILD", sCenter);
            float x = W / 2 - 150, y = 260;
            if (Btn(new Rect(x, y, 300, 50), "Play")) Go(Scr.Levels); y += 62;
            if (Btn(new Rect(x, y, 300, 50), "How to Play")) Go(Scr.Help); y += 62;
            if (Btn(new Rect(x, y, 300, 50), "High Scores")) Go(Scr.Scores); y += 62;
            if (Btn(new Rect(x, y, 300, 50), "Credits")) Go(Scr.Credits); y += 62;
            if (Btn(new Rect(x, y, 300, 50), "Quit"))
            {
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            }
        }

        void Panel(float w, float h, out Rect r)
        {
            r = new Rect(W / 2 - w / 2, 360 - h / 2, w, h);
            Rect(r, new Color(0.05f, 0.04f, 0.09f, 0.92f));
            Rect(new Rect(r.x, r.y, r.width, 4), Gold);
        }

        void DrawHelp()
        {
            Dim(0.6f);
            Panel(820, 600, out var r);
            GUI.Label(new Rect(r.x, r.y + 15, r.width, 50), "HOW TO PLAY", sH1);
            GUI.Label(new Rect(r.x + 40, r.y + 80, r.width - 80, 440),
                "Turn-based 1v1 duel on an 8x8 arena. Each turn: you act, the rival wizard acts, then all imps act. " +
                "Both wizards gain +1 mana per turn (max 6).\n\n" +
                "<b>Move</b> (free) - click a glowing tile next to you (8 directions).\n" +
                "<b>[1] Fireball</b> (2 mana) - hits the first thing in a straight line: 3 damage to a wizard, 2 to an imp, smashes a wall.\n" +
                "<b>[2] Stone Wall</b> (1 mana) - a wall within 2 tiles, lasts 3 turns, blocks fireballs and paths.\n" +
                "<b>[3] Blink</b> (2 mana) - teleport up to 3 tiles away.\n" +
                "<b>[4] Summon Imp</b> (3 mana) - a 3 HP imp that hunts the rival and claws (1 dmg) the turn it arrives. Max 2.\n" +
                "<b>[Space] Wait</b> - skip your action.   <b>Right-click / Esc</b>: cancel spell.   <b>Esc</b>: pause.\n\n" +
                "Win by bringing the rival to 0 HP. At turn 40 the wizard with more HP wins.\n" +
                "Score = 100xHP left + 50ximps alive + 10xturns under 40, x level multiplier.",
                new GUIStyle(sLabel) { richText = true });
            if (Btn(new Rect(r.x + r.width / 2 - 100, r.yMax - 70, 200, 48), "Back")) Go(Scr.Title);
        }

        void DrawLevels()
        {
            Dim(0.6f);
            GUI.Label(new Rect(0, 60, W, 60), "CHOOSE YOUR LEVEL", sH1);
            string[] desc =
            {
                "Thinks 1 move ahead and blunders often. 8 HP, no imps. Open arena. Score x1",
                "Thinks 3 moves ahead and rarely blunders. 10 HP, up to 1 imp. Two pillars. Score x1.5",
                "Thinks 5 moves ahead and never blunders. 12 HP, up to 2 imps. Four pillars. Score x2",
            };
            float w = 340, gap = 30, x0 = W / 2 - (3 * w + 2 * gap) / 2;
            for (int i = 0; i < 3; i++)
            {
                var r = new Rect(x0 + i * (w + gap), 170, w, 330);
                Rect(r, new Color(0.05f, 0.04f, 0.09f, 0.92f));
                Rect(new Rect(r.x, r.y, r.width, 4), i == 0 ? ColImpP : i == 1 ? Gold : ColRival);
                GUI.Label(new Rect(r.x, r.y + 20, w, 30), $"LEVEL {i + 1}", sCenter);
                GUI.Label(new Rect(r.x, r.y + 50, w, 50), LevelNames[i], new GUIStyle(sH1) { fontSize = 32 });
                GUI.Label(new Rect(r.x + 20, r.y + 110, w - 40, 120), desc[i], sCenter);
                if ((cleared & (1 << i)) != 0) GUI.Label(new Rect(r.x, r.y + 225, w, 30), "* CLEARED", new GUIStyle(sCenter) { normal = { textColor = Gold } });
                if (Btn(new Rect(r.x + 40, r.yMax - 70, w - 80, 50), "Duel!")) StartLevel(i);
            }
            if (Btn(new Rect(W / 2 - 100, 560, 200, 48), "Back")) Go(Scr.Title);
        }

        void Bar(Rect r, float frac, Color c)
        {
            Rect(r, new Color(0, 0, 0, 0.6f));
            Rect(new Rect(r.x + 2, r.y + 2, (r.width - 4) * Mathf.Clamp01(frac), r.height - 4), c);
        }

        void WizardStats(float x, float y, int s, string name)
        {
            GUI.Label(new Rect(x, y, 300, 28), name, sH2);
            Bar(new Rect(x, y + 30, 300, 22), board.hp[s] / (float)board.maxHp[s], s == 0 ? ColPlayer : ColRival);
            GUI.Label(new Rect(x + 8, y + 30, 290, 22), $"HP {board.hp[s]} / {board.maxHp[s]}", sSmall);
            for (int m = 0; m < BoardState.MaxMana; m++)
                Rect(new Rect(x + m * 34, y + 58, 28, 14), m < board.mana[s] ? new Color(0.4f, 0.8f, 1f) : new Color(1, 1, 1, 0.12f));
            GUI.Label(new Rect(x + 210, y + 52, 100, 24), $"Mana {board.mana[s]}", sSmall);
        }

        void DrawHud()
        {
            // left panel
            Rect(new Rect(10, 10, 320, 700), new Color(0.04f, 0.03f, 0.08f, 0.85f));
            float x = 20, y = 18;
            GUI.Label(new Rect(x, y, 300, 26), $"Level {level + 1}: {LevelNames[level]}    Turn {Mathf.Min(board.turn, BoardState.MaxTurns)}/{BoardState.MaxTurns}", sSmall);
            y += 32;
            WizardStats(x, y, 0, "YOU"); y += 90;
            WizardStats(x, y, 1, "THE " + LevelNames[level].ToUpper()); y += 92;
            GUI.Label(new Rect(x, y, 300, 28), $"Score (if you win now): {ComputeScore(true)}", sSmall); y += 26;
            GUI.Label(new Rect(x, y, 300, 28), $"High score: {(LoadScores().Count > 0 ? ScoreOf(LoadScores()[0]) : 0)}", sSmall); y += 36;

            GUI.Label(new Rect(x, y, 300, 28), "SPELLS", sH2); y += 32;
            bool canAct = phase == Phase.PlayerInput && !paused && scr == Scr.Duel;
            SpellButton(ref y, ActType.Move, "[M] Move (free)", canAct);
            SpellButton(ref y, ActType.Fireball, "[1] Fireball - 2 mana", canAct && board.mana[0] >= 2);
            SpellButton(ref y, ActType.Wall, "[2] Stone Wall - 1 mana", canAct && board.mana[0] >= 1);
            SpellButton(ref y, ActType.Blink, "[3] Blink - 2 mana", canAct && board.mana[0] >= 2);
            SpellButton(ref y, ActType.Summon, $"[4] Imp - 3 mana ({board.ImpCount(0)}/2)", canAct && board.mana[0] >= 3 && board.ImpCount(0) < 2);
            GUI.enabled = canAct;
            if (Btn(new Rect(x, y, 300, 40), "[Space] Wait", sBtn)) Select(ActType.Pass);
            GUI.enabled = true;
            y += 50;
            GUI.Label(new Rect(x, y, 300, 26), "Esc: pause   Right-click: cancel", sSmall);

            // right panel: log + imp FSM states
            float rx = W - 330;
            Rect(new Rect(rx, 10, 320, 700), new Color(0.04f, 0.03f, 0.08f, 0.85f));
            GUI.Label(new Rect(rx + 10, 18, 300, 28), "DUEL LOG", sH2);
            int lines = 17, start = Mathf.Max(0, log.Count - lines);
            float ly = 50;
            for (int i = start; i < log.Count; i++)
            {
                var c = GUI.color;
                GUI.color = new Color(1, 1, 1, i == log.Count - 1 ? 1f : 0.7f);
                GUI.Label(new Rect(rx + 10, ly, 300, 40), log[i], sSmall);
                GUI.color = c;
                ly += sSmall.CalcHeight(new GUIContent(log[i]), 300) + 4;
            }
            GUI.Label(new Rect(rx + 10, 540, 300, 28), "IMPS (FSM state)", sH2);
            float iy = 572;
            if (board.imps.Count == 0) GUI.Label(new Rect(rx + 10, iy, 300, 24), "none", sSmall);
            foreach (var imp in board.imps)
            {
                GUI.Label(new Rect(rx + 10, iy, 300, 24), $"{(imp.owner == 0 ? "Your" : LevelNames[level] + "'s")} imp #{imp.id}: {imp.mode}  ({imp.hp} HP)", sSmall);
                iy += 24;
            }

            // top status
            string status = phase == Phase.GameOver ? "" :
                rivalThinking ? $"The {LevelNames[level]} is thinking..." :
                phase == Phase.Busy ? "..." :
                selected == ActType.Move ? "Your turn - click a green tile to move, or pick a spell" :
                selected == ActType.Fireball ? "Fireball - click any orange tile to choose a direction" :
                $"{SpellName(selected)} - click a highlighted tile";
            GUI.Label(new Rect(340, 8, W - 680, 30), status, sCenter);
        }

        void SpellButton(ref float y, ActType t, string label, bool enabled)
        {
            GUI.enabled = enabled;
            if (Btn(new Rect(20, y, 300, 40), label, selected == t && phase == Phase.PlayerInput ? sBtnSel : sBtn))
            {
                if (t == ActType.Move) { selected = ActType.Move; RefreshHighlights(); }
                else Select(t);
            }
            GUI.enabled = true;
            y += 46;
        }

        void DrawPause()
        {
            Dim(0.6f);
            Panel(400, 360, out var r);
            GUI.Label(new Rect(r.x, r.y + 20, r.width, 50), "PAUSED", sH1);
            float x = r.x + 60, y = r.y + 100;
            if (Btn(new Rect(x, y, 280, 50), "Resume")) { paused = false; Time.timeScale = 1f; }
            y += 62;
            if (Btn(new Rect(x, y, 280, 50), "Restart Level")) StartLevel(level);
            y += 62;
            if (Btn(new Rect(x, y, 280, 50), "Quit to Title"))
            {
                StopAllCoroutines(); gameId++; paused = false; Time.timeScale = 1f; phase = Phase.GameOver;
                ClearPieces(); Go(Scr.Title);
            }
        }

        void DrawResult()
        {
            Dim(0.5f);
            Panel(560, 470, out var r);
            var st = new GUIStyle(sTitle) { fontSize = 56 };
            st.normal.textColor = lastWon ? Gold : ColRival;
            GUI.Label(new Rect(r.x, r.y + 20, r.width, 70), resultTitle, st);
            string sub = lastWon ? $"You defeated the {LevelNames[level]}!" :
                resultTitle == "DRAW" ? "Turn 40 reached with equal HP." : "Your wizard has fallen.";
            GUI.Label(new Rect(r.x, r.y + 95, r.width, 30), sub, sCenter);
            string breakdown = lastWon
                ? $"HP left {board.hp[0]} x 100   +   imps {board.ImpCount(0)} x 50   +   turns under 40: {Mathf.Max(0, BoardState.MaxTurns - board.turn)} x 10\nx {Mult[level]} ({LevelNames[level]})"
                : $"Damage dealt {board.maxHp[1] - board.hp[1]} x 25  x {Mult[level]}";
            GUI.Label(new Rect(r.x + 20, r.y + 135, r.width - 40, 60), breakdown, new GUIStyle(sSmall) { alignment = TextAnchor.MiddleCenter });
            GUI.Label(new Rect(r.x, r.y + 195, r.width, 50), $"SCORE: {lastScore}", new GUIStyle(sH1) { fontSize = 36 });
            if (newHigh) GUI.Label(new Rect(r.x, r.y + 240, r.width, 30), "* NEW HIGH SCORE *", new GUIStyle(sCenter) { normal = { textColor = Gold } });

            float bw = 230, x1 = r.x + 40, x2 = r.xMax - 40 - bw, y = r.y + 290;
            if (lastWon && level < 2)
            {
                if (Btn(new Rect(x1, y, bw, 48), "Next Level")) StartLevel(level + 1);
            }
            else if (Btn(new Rect(x1, y, bw, 48), lastWon ? "Play Again" : "Retry")) StartLevel(level);
            if (Btn(new Rect(x2, y, bw, 48), "Level Select")) { ClearPieces(); Go(Scr.Levels); }
            y += 62;
            if (Btn(new Rect(x1, y, bw, 48), "Continue")) { ClearPieces(); Go(Scr.Scores); }
            if (Btn(new Rect(x2, y, bw, 48), "Title")) { ClearPieces(); Go(Scr.Title); }
        }

        void DrawScores()
        {
            Dim(0.65f);
            Panel(620, 560, out var r);
            GUI.Label(new Rect(r.x, r.y + 15, r.width, 50), "HALL OF FAME", sH1);
            GUI.Label(new Rect(r.x, r.y + 65, r.width, 26), "Top 5 duels - thanks for playing the alpha!", sCenter);
            var list = LoadScores();
            float y = r.y + 110;
            if (list.Count == 0) GUI.Label(new Rect(r.x, y, r.width, 30), "No duels recorded yet.", sCenter);
            for (int i = 0; i < list.Count; i++)
            {
                var p = list[i].Split('|');
                GUI.Label(new Rect(r.x + 70, y, 60, 34), $"{i + 1}.", sH2);
                GUI.Label(new Rect(r.x + 120, y, 150, 34), p[0], sH2);
                GUI.Label(new Rect(r.x + 260, y + 2, 300, 34), p.Length > 2 ? $"{p[1]}  -  {p[2]}" : "", sLabel);
                y += 44;
            }
            float bx = r.x + r.width / 2 - 310 / 2;
            if (Btn(new Rect(bx, r.yMax - 140, 150, 48), "Play")) Go(Scr.Levels);
            if (Btn(new Rect(bx + 160, r.yMax - 140, 150, 48), "Credits")) Go(Scr.Credits);
            if (Btn(new Rect(bx, r.yMax - 80, 310, 48), "Title")) Go(Scr.Title);
        }

        void DrawCredits()
        {
            Dim(0.65f);
            Panel(640, 520, out var r);
            GUI.Label(new Rect(r.x, r.y + 15, r.width, 50), "CREDITS", sH1);
            GUI.Label(new Rect(r.x + 40, r.y + 90, r.width - 80, 330),
                "Wizard Duel Arena - CS 481 Final Project (Alpha)\n\n" +
                "Design & development: the CS 481 student team of one\n" +
                "AI: alpha-beta minimax rival, FSM imps with A* pathfinding\n\n" +
                "Alpha placeholder art: generated squares, circles and capsules\n" +
                "Alpha music & SFX: procedurally synthesized in code\n\n" +
                "Planned final assets (CC0): Kenney Tiny Dungeon, Particle Pack, RPG Audio,\n" +
                "Impact Sounds, Interface Sounds; music from OpenGameArt.\n\n" +
                "Built with Unity 6.", sCenter);
            if (Btn(new Rect(r.x + r.width / 2 - 100, r.yMax - 70, 200, 48), "Back")) Go(Scr.Title);
        }
    }
}
