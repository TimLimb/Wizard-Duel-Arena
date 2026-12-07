using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace WizardDuel
{
    /// <summary>Builds the whole 2D game at runtime: board, pieces, screens, HUD and turn flow.
    /// Characters are animated from the sheets in Assets/Resources/Sprites/Anim (see SpriteAnim);
    /// anything missing falls back to generated squares / circles / capsules.</summary>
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
        // pillar (x, y) pairs, point-symmetric about the centre of the 16x16 arena
        static readonly int[][] Pillars = {
            new int[0],
            new[] { 4, 6, 11, 9, 7, 4, 8, 11 },
            new[] { 4, 6, 11, 9, 7, 4, 8, 11, 2, 10, 13, 5, 10, 2, 5, 13 } };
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
        readonly SpriteAnim[] wizAnim = new SpriteAnim[2];
        readonly Dictionary<int, SpriteAnim> impAnim = new Dictionary<int, SpriteAnim>();
        Dictionary<string, Sprite[]> clipsPlayer, clipsRival, clipsImp;
        Sprite floorA, floorB, floorC, wallSp, pillarSp;
        const int OrderFx = 300;

        // ---- juice: damage numbers, screen shake, smooth HP bars ----
        struct Popup { public Vector3 pos; public string text; public Color col; public float t0; }
        readonly List<Popup> popups = new List<Popup>();
        readonly int[] seenHp = new int[2];
        readonly Dictionary<int, (int hp, Vector3 pos)> seenImp = new Dictionary<int, (int, Vector3)>();
        readonly float[] shownHp = new float[2];
        float shake;
        static readonly Vector3 CamBase = new Vector3((N - 1) / 2f, (N - 1) / 2f, -10f);

        // ---- danger lines: tiles the rival could fireball next turn ----
        readonly SpriteRenderer[] dangerR = new SpriteRenderer[N * N];
        readonly SpriteRenderer[] glowR = new SpriteRenderer[N * N];
        static readonly Color ColGlow = new Color(0.55f, 0.5f, 1f);
        bool showDanger = true;
        string rivalPlan = "";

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
            cam.orthographicSize = (N + 2.4f) / 2f;
            cam.transform.position = CamBase;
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
            sprites["glow"] = MakeGlowSprite();

            // Kenney Tiny Dungeon (CC0) tiles for the floor, Stone Wall and pillars.
            floorA = LoadTile("floor"); floorB = LoadTile("floor2"); floorC = LoadTile("floor3");
            wallSp = LoadTile("wall"); pillarSp = LoadTile("pillar");

            // Wizard Pack (player), Evil Wizard (rival): one horizontal strip per animation.
            clipsPlayer = SpriteAnim.LoadStrips("Player", new[] {
                ("idle", "Idle", 6), ("move", "Run", 8), ("cast", "Attack1", 8), ("fire", "Attack2", 8),
                ("hit", "Hit", 4), ("death", "Death", 7) }, 2.1f, new Vector2(0.476f, 0.258f));
            clipsRival = SpriteAnim.LoadStrips("Rival", new[] {
                ("idle", "Idle", 8), ("move", "Move", 8), ("cast", "Attack", 8), ("fire", "Attack", 8),
                ("hit", "Hit", 4), ("death", "Death", 5) }, 2.63f, new Vector2(0.48f, 0.327f));
            // Imp sheet: 8x12 grid of 32 px cells; the top half faces right.
            clipsImp = SpriteAnim.LoadGrid("Imp/Imp", 8, 12, new[] {
                ("idle", 0, 7), ("move", 1, 8), ("attack", 2, 6), ("hit", 3, 4), ("death", 4, 6) },
                1.48f, new Vector2(0.47f, 0.02f));
        }

        /// <summary>Soft inner glow for a tile: transparent centre, light fading in toward the edges.</summary>
        static Sprite MakeGlowSprite()
        {
            const int S = 64;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[S * S];
            for (int y = 0; y < S; y++)
                for (int x = 0; x < S; x++)
                {
                    float u = Mathf.Abs((x + 0.5f) / S * 2f - 1f), v = Mathf.Abs((y + 0.5f) / S * 2f - 1f);
                    float edge = Mathf.Max(u, v);                       // 0 centre .. 1 edge
                    float a = Mathf.Pow(Mathf.Clamp01((edge - 0.45f) / 0.55f), 2.2f);
                    px[y * S + x] = new Color32(255, 255, 255, (byte)(255 * a));
                }
            tex.SetPixels32(px); tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), S);
        }

        static Sprite LoadTile(string n)
        {
            var t = Resources.Load<Texture2D>("Sprites/Anim/Tiles/" + n);
            if (t == null) return null;
            t.filterMode = FilterMode.Point; t.wrapMode = TextureWrapMode.Clamp;
            return Sprite.Create(t, new Rect(0, 0, t.width, t.height), new Vector2(0.5f, 0.5f), t.width, 0, SpriteMeshType.FullRect);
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
            Quad("FrameGlow", world, sq, new Color(0.55f, 0.42f, 0.2f), (Vector3)(Vector2)CamBase, Vector2.one * (N + 0.72f), -2);
            Quad("Frame", world, sq, new Color(0.1f, 0.08f, 0.14f), (Vector3)(Vector2)CamBase, Vector2.one * (N + 0.6f), -1);
            var tileSp = Spr("tile", "square");
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    if (floorA != null)
                    {
                        var fl = (x * 7 + y * 13) % 29 == 0 ? floorC : (x * 5 + y * 3) % 23 == 4 ? floorB : floorA;
                        // desaturated so red danger lines, orange fireball lanes and the red rival stand out
                        Quad($"Tile {x},{y}", world, fl, (x + y) % 2 == 0 ? new Color(0.5f, 0.5f, 0.6f) : new Color(0.42f, 0.42f, 0.52f), P(x, y), Vector2.one, 0);
                    }
                    else Quad($"Tile {x},{y}", world, tileSp, (x + y) % 2 == 0 ? ColTileA : ColTileB, P(x, y), new Vector2(0.97f, 0.97f), 0);
                    glowR[y * N + x] = Quad($"Glow {x},{y}", world, sprites["glow"], Color.clear, P(x, y), Vector2.one, 1);
                    var dr = Quad($"Danger {x},{y}", world, sq, new Color(1f, 0.15f, 0.1f, 0.2f), P(x, y), new Vector2(0.96f, 0.96f), 2);
                    dr.enabled = false;
                    dangerR[y * N + x] = dr;
                    var h = Quad($"Hi {x},{y}", world, sq, Color.clear, P(x, y), new Vector2(0.9f, 0.9f), 3);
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
            root.gameObject.AddComponent<SortingGroup>();
            var clips = side == 0 ? clipsPlayer : clipsRival;
            if (clips != null)
            {
                var team = side == 0 ? ColPlayer : ColRival; team.a = 0.55f;
                Quad("Ring", root, sprites["circle"], team, new Vector3(0, -0.38f), new Vector2(0.75f, 0.28f), 0);
                var r = Quad("Body", root, clips["idle"][0], Color.white, new Vector3(0, -0.42f), Vector2.one, 5);
                wizAnim[side] = r.gameObject.AddComponent<SpriteAnim>();
                wizAnim[side].Init(r, clips, side == 0 ? 4 : 2);
                return root;
            }
            var custom = Resources.Load<Sprite>("Sprites/" + (side == 0 ? "wizard_player" : "wizard_rival"));
            if (custom != null) { Quad("Body", root, custom, Color.white, Vector3.zero, Vector2.one * 0.9f, 4); return root; }
            Color c = side == 0 ? ColPlayer : ColRival;
            var body = Quad("Body", root, sprites["capsule"], c, Vector3.zero, new Vector2(0.75f, 0.95f), 4).transform;
            Quad("Head", body, sprites["circle"], new Color(1f, 0.85f, 0.7f), new Vector3(0, 0.22f), new Vector2(0.38f, 0.3f), 5);
            Quad("Hat", body, sprites["square"], c * 0.6f + Color.black * 0.4f, new Vector3(0, 0.42f), new Vector2(0.55f, 0.16f), 6);
            Quad("Orb", body, sprites["circle"], side == 0 ? new Color(0.6f, 0.95f, 1f) : new Color(1f, 0.85f, 0.3f), new Vector3(0.42f, -0.05f), new Vector2(0.22f, 0.18f), 6);
            return root;
        }

        Transform MakeImp(int owner, out SpriteAnim anim)
        {
            anim = null;
            var root = new GameObject(owner == 0 ? "Imp_Player" : "Imp_Rival").transform;
            root.SetParent(world, false);
            root.gameObject.AddComponent<SortingGroup>();
            if (clipsImp != null)
            {
                var team = owner == 0 ? ColImpP : ColImpR; team.a = 0.6f;
                Quad("Ring", root, sprites["circle"], team, new Vector3(0, -0.3f), new Vector2(0.55f, 0.2f), 0);
                var r = Quad("Body", root, clipsImp["idle"][0], Color.white, new Vector3(0, -0.33f), Vector2.one, 5);
                anim = r.gameObject.AddComponent<SpriteAnim>();
                anim.Init(r, clipsImp, 2);
                return root;
            }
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
            var tile = pillar ? pillarSp : wallSp;
            var r = tile != null
                ? Quad(pillar ? "Pillar" : "Wall", world, tile, Color.white, P(idx % N, idx / N), Vector2.one, RowOrder(idx / N) + 2)
                : Quad(pillar ? "Pillar" : "Wall", world, Spr(pillar ? "pillar" : "wall", "square"),
                    pillar ? ColPillar : ColWall, P(idx % N, idx / N), new Vector2(0.85f, 0.85f), RowOrder(idx / N) + 2);
            return r.gameObject;
        }

        void NewBoard(int lv)
        {
            board = new BoardState();
            board.rivalName = LevelNames[lv];
            board.hp[0] = board.maxHp[0] = 10;
            board.hp[1] = board.maxHp[1] = RivalHp[lv];
            board.mana[0] = board.mana[1] = 3;
            board.wx[0] = N / 2 - 1; board.wy[0] = 1;
            board.wx[1] = N / 2; board.wy[1] = N - 2;
            board.impCap[0] = 2; board.impCap[1] = RivalImpCap[lv];
            var p = Pillars[lv];
            for (int i = 0; i < p.Length; i += 2) board.walls[p[i + 1] * N + p[i]] = BoardState.Pillar;
        }

        void ClearPieces()
        {
            foreach (var t in impObj.Values) if (t) Destroy(t.gameObject);
            impObj.Clear();
            impAnim.Clear();
            for (int i = 0; i < wallObj.Length; i++) if (wallObj[i]) { Destroy(wallObj[i]); wallObj[i] = null; }
            foreach (Transform t in fxRoot) Destroy(t.gameObject);
        }

        void SyncVisuals()
        {
            var alive = new HashSet<int>();
            foreach (var i in board.imps)
            {
                alive.Add(i.id);
                if (!impObj.ContainsKey(i.id))
                {
                    var t = MakeImp(i.owner, out var an); t.position = P(i.x, i.y); impObj[i.id] = t;
                    if (an) impAnim[i.id] = an;
                }
            }
            var dead = new List<int>();
            foreach (var kv in impObj) if (!alive.Contains(kv.Key)) dead.Add(kv.Key);
            foreach (var id in dead)
            {
                var go = impObj[id].gameObject;
                if (impAnim.TryGetValue(id, out var an))
                {   // let the death animation play out, then remove the body
                    go.transform.SetParent(fxRoot, true);
                    Destroy(go, an.Play("death", 10f, true) + 0.5f);
                    impAnim.Remove(id);
                }
                else { Flash(go.transform.position, Color.gray, 0.8f); Destroy(go); }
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
            TrackDamage(phase == Phase.Busy);
        }

        /// <summary>Compare HP with what was last seen; during a turn, spawn "-3" popups and shake the camera.</summary>
        void TrackDamage(bool show)
        {
            for (int s = 0; s < 2; s++)
            {
                int d = seenHp[s] - board.hp[s];
                if (d > 0 && show)
                {
                    AddPopup(wiz[s].position + new Vector3(0, 0.35f), "-" + d, new Color(1f, 0.35f, 0.25f));
                    shake = Mathf.Max(shake, 0.16f);
                }
                seenHp[s] = board.hp[s];
            }
            var alive = new HashSet<int>();
            foreach (var imp in board.imps)
            {
                alive.Add(imp.id);
                var pos = P(imp.x, imp.y);
                if (show && seenImp.TryGetValue(imp.id, out var o) && o.hp > imp.hp)
                {
                    AddPopup(pos + new Vector3(0, 0.2f), "-" + (o.hp - imp.hp), new Color(1f, 0.65f, 0.3f));
                    shake = Mathf.Max(shake, 0.06f);
                }
                seenImp[imp.id] = (imp.hp, pos);
            }
            var gone = new List<int>();
            foreach (var kv in seenImp) if (!alive.Contains(kv.Key)) gone.Add(kv.Key);
            foreach (var id in gone)
            {
                if (show) { AddPopup(seenImp[id].pos + new Vector3(0, 0.2f), "-" + seenImp[id].hp, new Color(1f, 0.65f, 0.3f)); shake = Mathf.Max(shake, 0.08f); }
                seenImp.Remove(id);
            }
        }

        void AddPopup(Vector3 pos, string text, Color c) => popups.Add(new Popup { pos = pos, text = text, col = c, t0 = Time.time });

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
            float needed = (N + 1f) * 720f / (2f * middle);      // board frame + breathing room
            cam.orthographicSize = Mathf.Max((N + 2.4f) / 2f, needed);
        }

        void Update()
        {
            FitCamera();
            float dt = Time.deltaTime, t = Time.unscaledTime;
            shake = Mathf.MoveTowards(shake, 0f, dt * 0.9f);
            cam.transform.position = CamBase + (Vector3)(Random.insideUnitCircle * shake * 0.6f);
            if (board != null)
            {
                for (int s = 0; s < 2; s++) shownHp[s] = Mathf.MoveTowards(shownHp[s], board.hp[s], dt * 4f);
                for (int s = 0; s < 2; s++)
                {
                    Vector3 goal = P(board.wx[s], board.wy[s]), delta = goal - wiz[s].position;
                    wiz[s].position = Vector3.MoveTowards(wiz[s].position, goal, 4.5f * dt);
                    SetRowOrder(wiz[s]);
                    var an = wizAnim[s];
                    if (an)
                    {
                        bool moving = delta.sqrMagnitude > 0.0004f;
                        an.SetBase(moving ? "move" : "idle");
                        if (moving) an.Face(delta.x);
                        else if (!an.Busy) an.Face(wiz[1 - s].position.x - wiz[s].position.x);
                        continue;
                    }
                    var body = wiz[s].Find("Body");
                    if (body) body.localPosition = new Vector3(0, Mathf.Sin(t * 3f + s * 1.7f) * 0.04f, 0);
                }
                foreach (var i in board.imps)
                    if (impObj.TryGetValue(i.id, out var tr))
                    {
                        Vector3 goal = P(i.x, i.y), delta = goal - tr.position;
                        tr.position = Vector3.MoveTowards(tr.position, goal, 6f * dt);
                        SetRowOrder(tr);
                        if (impAnim.TryGetValue(i.id, out var an))
                        {
                            bool moving = delta.sqrMagnitude > 0.0004f;
                            an.SetBase(moving ? "move" : "idle");
                            if (moving) an.Face(delta.x);
                            else if (!an.Busy) an.Face(wiz[1 - i.owner].position.x - tr.position.x);
                        }
                        else tr.localScale = Vector3.one * (1f + Mathf.Sin(t * 6f + i.id) * 0.06f);
                    }
            }
            for (int i = 0; i < N * N; i++)
            {
                if (dangerR[i].enabled) dangerR[i].color = new Color(1f, 0.12f, 0.08f, 0.19f + Mathf.Sin(t * 3f) * 0.05f);
                // slight arcane glow on every tile, with a slow wave rolling diagonally across the arena
                var g = ColGlow; g.a = 0.16f + 0.07f * Mathf.Sin(t * 1.4f - (i % N + i / N) * 0.55f);
                glowR[i].color = g;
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

        /// <summary>Rows nearer the top of the board draw behind rows below them, so tall sprites overlap correctly.</summary>
        static int RowOrder(int y) => 10 + (N - 1 - y) * 10;

        static void SetRowOrder(Transform t)
        {
            var g = t.GetComponent<SortingGroup>();
            if (g) g.sortingOrder = RowOrder(Mathf.Clamp(Mathf.RoundToInt(t.position.y), 0, N - 1)) + 5;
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
            foreach (var an in wizAnim) if (an) an.ResetAnim();
            popups.Clear(); shake = 0f; rivalPlan = "";
            for (int s = 0; s < 2; s++) shownHp[s] = board.hp[s];
            log.Clear();
            AddLog($"Level {lv + 1}: The {LevelNames[lv]} challenges you to a duel!");
            selected = ActType.Move;
            phase = Phase.PlayerInput;
            rivalThinking = false;
            Go(Scr.Duel);
        }

#if UNITY_EDITOR
        /// <summary>Editor-only: stage screens for slide screenshots. 0 = mid-duel, 1 = title, 2 = levels, 3 = victory, 4 = help, 5 = credits.</summary>
        public void DebugShowcase(int which)
        {
            if (which == 1) { Go(Scr.Title); return; }
            if (which == 2) { Go(Scr.Levels); return; }
            if (which == 4) { Go(Scr.Help); return; }
            if (which == 5) { Go(Scr.Credits); return; }
            StartLevel(2);
            board.wx[0] = 5; board.wy[0] = 3; board.wx[1] = 10; board.wy[1] = 11;
            board.hp[0] = 7; board.hp[1] = 8; board.mana[0] = 4; board.mana[1] = 3; board.turn = 9;
            board.walls[7 * N + 7] = 2;
            board.imps.Add(new ImpData { id = board.nextImpId++, x = 10, y = 10, hp = 3, owner = 0, mode = ImpMode.Attack });
            board.imps.Add(new ImpData { id = board.nextImpId++, x = 7, y = 5, hp = 1, owner = 0, mode = ImpMode.Flee });
            board.imps.Add(new ImpData { id = board.nextImpId++, x = 6, y = 8, hp = 3, owner = 1, mode = ImpMode.Seek });
            log.Clear();
            foreach (var s in new[] {
                "Level 3: The Archmage challenges you to a duel!", "You summoned an imp!", "The Archmage raised a stone wall.",
                "Your fireball smashed a wall.", "The Archmage summoned an imp!", "Your imp clawed the Archmage!",
                "The Archmage's fireball scorched your imp (1 HP left).", "Your imp clawed the Archmage!", "You summoned an imp!",
                "The Archmage's fireball hit you for 3!", "Your imp clawed the Archmage!" }) AddLog(s);
            ClearPieces(); SyncVisuals(); SnapPieces();
            for (int s = 0; s < 2; s++) shownHp[s] = board.hp[s];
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
            for (int i = 0; i < N * N; i++) { hiR[i].enabled = false; dirAt[i] = 0; dangerR[i].enabled = false; }
            if (scr != Scr.Duel || phase != Phase.PlayerInput || board == null) return;
            if (showDanger && board.mana[1] >= 2)
                for (int d = 0; d < 8; d++)
                {
                    int x = board.wx[1] + BoardState.DX[d], y = board.wy[1] + BoardState.DY[d];
                    while (BoardState.In(x, y))
                    {
                        dangerR[y * N + x].enabled = true;
                        if (board.Occupied(x, y)) break;
                        x += BoardState.DX[d]; y += BoardState.DY[d];
                    }
                }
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

        /// <summary>Would the rival have a fireball line on you if you stood on (x, y)?</summary>
        bool Exposed(int x, int y)
        {
            if (board.mana[1] < 2) return false;
            var c = board.Clone();
            c.wx[0] = x; c.wy[0] = y;
            return c.HasShot(1);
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
            yield return PlayFx(fx, 0);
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

            rivalPlan = DescribeAction(ra);
            fx.Clear();
            board.Apply(1, ra, fx, log);
            yield return PlayFx(fx, 1);
            if (id != gameId) yield break;
            if (board.IsOver) { EndGame(); yield break; }

            fx.Clear();
            board.EndRound(true, fx, log);
            yield return PlayFx(fx, -1);
            if (id != gameId) yield break;
            while (log.Count > 50) log.RemoveAt(0);
            if (board.IsOver) { EndGame(); yield break; }

            phase = Phase.PlayerInput;
            RefreshHighlights();
            Sfx("turn");
        }

        static string DescribeAction(GameAction a)
        {
            switch (a.type)
            {
                case ActType.Fireball: return "Fireball " + Arrow(a.x, a.y);
                case ActType.Move: return $"Move to ({a.x + 1},{a.y + 1})";
                case ActType.Wall: return $"Stone Wall at ({a.x + 1},{a.y + 1})";
                case ActType.Blink: return $"Blink to ({a.x + 1},{a.y + 1})";
                case ActType.Summon: return "Summon Imp";
                default: return "Wait";
            }
        }

        static string Arrow(int dx, int dy) =>
            dy > 0 ? (dx > 0 ? "up-right" : dx < 0 ? "up-left" : "up") :
            dy < 0 ? (dx > 0 ? "down-right" : dx < 0 ? "down-left" : "down") : (dx > 0 ? "right" : "left");

        void EndGame()
        {
            phase = Phase.GameOver;
            int w = board.Winner;
            lastWon = w == 0;
            lastScore = ComputeScore(lastWon);
            if (w >= 0 && wizAnim[1 - w] && !wizAnim[1 - w].Dead) wizAnim[1 - w].Play("death", 9f, true);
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
        /// <summary>Animate one actor's events. side = 0 player, 1 rival, -1 the imps' phase.</summary>
        IEnumerator PlayFx(List<FxEvent> fx, int side)
        {
            var caster = side >= 0 ? wizAnim[side] : null;
            foreach (var e in fx)
            {
                Vector3 a = P(e.fx, e.fy), b = P(e.tx, e.ty);
                switch (e.type)
                {
                    case FxType.Move: Sfx("move"); yield return new WaitForSeconds(0.25f); break;
                    case FxType.Fireball:
                        if (caster)
                        {
                            caster.Face(e.tx != e.fx ? e.tx - e.fx : wiz[1 - side].position.x - wiz[side].position.x);
                            caster.Play("fire", 14f);
                            yield return new WaitForSeconds(caster.ReleaseTime(14f));
                        }
                        Sfx("fireball");
                        yield return Projectile(a, b);
                        bool wallHit = board.WizardAt(e.tx, e.ty) < 0 && board.ImpAt(e.tx, e.ty) == null && wallObj[e.ty * N + e.tx] != null;
                        Sfx(wallHit ? "smash" : "hit"); Flash(b, ColFire, 1.4f); HitAt(e.tx, e.ty); SyncVisuals();
                        yield return new WaitForSeconds(0.25f);
                        break;
                    case FxType.Wall:
                        yield return CastAnim(caster);
                        Sfx("wall"); SyncVisuals(); Flash(b, ColWall, 1f); yield return new WaitForSeconds(0.2f); break;
                    case FxType.Blink:
                        yield return CastAnim(caster);
                        Sfx("blink"); Flash(a, ColBlink, 1f); SnapPieces(); Flash(b, ColBlink, 1f); yield return new WaitForSeconds(0.25f); break;
                    case FxType.Summon:
                        yield return CastAnim(caster);
                        Sfx("summon"); SyncVisuals(); Flash(b, ColSummon, 1f); yield return new WaitForSeconds(0.3f); break;
                    case FxType.ImpMove: SyncVisuals(); yield return new WaitForSeconds(0.12f); break;
                    case FxType.ImpAttack:
                        foreach (var imp in board.imps)
                            if (imp.x == e.fx && imp.y == e.fy && impAnim.TryGetValue(imp.id, out var ia))
                            { ia.Face(e.tx - e.fx); ia.Play("attack", 14f); break; }
                        yield return new WaitForSeconds(0.18f);
                        Sfx("claw"); Flash(b, Color.red, 0.7f); HitAt(e.tx, e.ty); SyncVisuals();
                        yield return new WaitForSeconds(0.22f);
                        break;
                }
            }
            SyncVisuals();
            yield return new WaitForSeconds(0.1f);
        }

        IEnumerator CastAnim(SpriteAnim caster)
        {
            if (caster == null) yield break;
            Sfx("cast");
            caster.Play("cast", 16f);
            yield return new WaitForSeconds(0.3f);
        }

        /// <summary>Flinch whatever stands on (x, y). Dead imps are handled by SyncVisuals, dead wizards by EndGame.</summary>
        void HitAt(int x, int y)
        {
            for (int s = 0; s < 2; s++)
                if (board.wx[s] == x && board.wy[s] == y && wizAnim[s] && board.hp[s] > 0) wizAnim[s].Play("hit", 12f);
            foreach (var imp in board.imps)
                if (imp.x == x && imp.y == y && impAnim.TryGetValue(imp.id, out var an)) an.Play("hit", 12f);
        }

        IEnumerator Projectile(Vector3 a, Vector3 b)
        {
            var r = Quad("Fireball", fxRoot, Spr("fireball", "circle"), ColFire, a, new Vector2(0.38f, 0.38f), OrderFx + 1);
            var core = Quad("Core", r.transform, sprites["circle"], new Color(1f, 0.95f, 0.6f), Vector3.zero, new Vector2(0.5f, 0.5f), OrderFx + 2);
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
            var r = Quad("Flash", fxRoot, sprites["circle"], c, pos, Vector2.one * 0.2f, OrderFx);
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
        // UI: IMGUI with Kenney fonts and generated pixel-bordered boxes
        GUIStyle sTitle, sH1, sH2, sLabel, sSmall, sBtn, sBtnSel, sWorld, sCenter, sPanel, sTip;
        float S => Screen.height / 720f;
        float W => Screen.width / S;

        /// <summary>A 12x12 pixel box: border, fill and a lighter top edge; corners cut for a pixel-art look.</summary>
        static Texture2D Box(Color fill, Color border, Color top)
        {
            const int n = 12;
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            var px = new Color[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    bool edge = x < 2 || y < 2 || x >= n - 2 || y >= n - 2;
                    bool corner = (x == 0 || x == n - 1) && (y == 0 || y == n - 1);
                    px[y * n + x] = corner ? Color.clear : edge ? border : (y >= n - 4 ? top : fill);
                }
            t.SetPixels(px); t.Apply();
            return t;
        }

        void EnsureStyles()
        {
            if (sTitle != null) return;
            var body = Resources.Load<Font>("Fonts/KenneyMiniSquare");
            var head = Resources.Load<Font>("Fonts/KenneyFuture");
            if (body == null) body = GUI.skin.font;
            if (head == null) head = body;

            sTitle = new GUIStyle(GUI.skin.label) { font = head, fontSize = 60, alignment = TextAnchor.MiddleCenter };
            sTitle.normal.textColor = Gold;
            sH1 = new GUIStyle(sTitle) { fontSize = 36 };
            sH2 = new GUIStyle(GUI.skin.label) { font = head, fontSize = 18 };
            sH2.normal.textColor = Gold;
            sLabel = new GUIStyle(GUI.skin.label) { font = body, fontSize = 18, wordWrap = true, richText = true };
            sLabel.normal.textColor = Color.white;
            sSmall = new GUIStyle(sLabel) { fontSize = 15 };
            sCenter = new GUIStyle(sLabel) { alignment = TextAnchor.MiddleCenter };

            var border = new RectOffset(4, 4, 4, 4);
            sBtn = new GUIStyle(GUI.skin.button) { font = body, fontSize = 18, wordWrap = true, border = border, alignment = TextAnchor.MiddleCenter };
            sBtn.normal.background = sBtn.focused.background = Box(new Color(0.13f, 0.1f, 0.2f), new Color(0.42f, 0.34f, 0.58f), new Color(0.19f, 0.15f, 0.28f));
            sBtn.hover.background = Box(new Color(0.2f, 0.15f, 0.3f), Gold, new Color(0.28f, 0.22f, 0.4f));
            sBtn.active.background = Box(new Color(0.3f, 0.2f, 0.1f), Gold, new Color(0.4f, 0.3f, 0.15f));
            sBtn.normal.textColor = sBtn.focused.textColor = Color.white;
            sBtn.hover.textColor = sBtn.active.textColor = Gold;
            sBtnSel = new GUIStyle(sBtn);
            sBtnSel.normal.background = sBtnSel.hover.background = sBtnSel.focused.background =
                Box(new Color(0.32f, 0.24f, 0.1f), Gold, new Color(0.45f, 0.35f, 0.15f));
            sBtnSel.normal.textColor = sBtnSel.focused.textColor = sBtnSel.hover.textColor = Gold;

            sPanel = new GUIStyle { border = border };
            sPanel.normal.background = Box(new Color(0.05f, 0.04f, 0.09f, 0.94f), new Color(0.72f, 0.57f, 0.28f), new Color(0.09f, 0.07f, 0.14f, 0.94f));
            sTip = new GUIStyle(sSmall) { border = border, padding = new RectOffset(10, 10, 8, 8) };
            sTip.normal.background = Box(new Color(0.08f, 0.06f, 0.13f, 0.97f), Gold, new Color(0.12f, 0.09f, 0.19f, 0.97f));

            sWorld = new GUIStyle(GUI.skin.label) { font = body, alignment = TextAnchor.MiddleCenter };
            sWorld.normal.textColor = Color.white;
        }

        static void Rect(Rect r, Color c)
        {
            var old = GUI.color; GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }

        void PanelBox(Rect r) => GUI.Box(r, GUIContent.none, sPanel);

        void Dim(float a) => Rect(new Rect(0, 0, W, 720), new Color(0, 0, 0, a));

        bool Btn(Rect r, string text, GUIStyle st = null, string tip = null)
        {
            bool b = GUI.Button(r, new GUIContent(text, tip), st ?? sBtn);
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

            if (scr == Scr.Duel || scr == Scr.Victory || scr == Scr.Defeat) DrawWorldLabels();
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
                case KeyCode.D: ToggleDanger(); break;
                default: return;
            }
            e.Use();
        }

        void ToggleDanger() { showDanger = !showDanger; Sfx("click"); RefreshHighlights(); }

        void DrawWorldLabels()
        {
            sWorld.fontSize = Mathf.RoundToInt(12 * S);
            for (int s = 0; s < 2; s++)
            {
                string txt = $"{board.hp[s]} HP";
                if (s == 1 && rivalThinking) txt = "thinking" + new string('.', 1 + (int)(Time.time * 3) % 3);
                WorldLabel(wiz[s].position + new Vector3(0, 0.72f), txt, s == 0 ? ColImpP : ColImpR);
            }
            foreach (var i in board.imps)
                if (impObj.TryGetValue(i.id, out var t))
                    WorldLabel(t.position + new Vector3(0, 0.42f), $"{i.mode} {i.hp}", Color.white);

            // floating damage numbers: pop in large, drift up, fade out
            for (int i = popups.Count - 1; i >= 0; i--)
            {
                float age = Time.time - popups[i].t0;
                if (age > 1.1f) { popups.RemoveAt(i); continue; }
                var c = popups[i].col; c.a = Mathf.Clamp01(1.6f - age * 1.5f);
                sWorld.fontSize = Mathf.RoundToInt((22f + 12f * Mathf.Clamp01(1f - age / 0.15f)) * S);
                WorldLabel(popups[i].pos + Vector3.up * age * 0.7f, popups[i].text, c);
            }
        }

        void WorldLabel(Vector3 world, string text, Color c)
        {
            var p = cam.WorldToScreenPoint(world);
            var r = new Rect(p.x - 80 * S, Screen.height - p.y - 16 * S, 160 * S, 32 * S);
            var sh = new Rect(r.x + 2f * S, r.y + 2f * S, r.width, r.height);
            sWorld.normal.textColor = new Color(0, 0, 0, c.a); GUI.Label(sh, text, sWorld);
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
            GUI.Label(new Rect(0, 95, W, 90), "WIZARD DUEL ARENA", sTitle);
            GUI.Label(new Rect(0, 180, W, 30), "chess with fireballs   -   BETA BUILD", sCenter);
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
            PanelBox(r);
        }

        void DrawHelp()
        {
            Dim(0.6f);
            Panel(860, 620, out var r);
            GUI.Label(new Rect(r.x, r.y + 15, r.width, 50), "HOW TO PLAY", sH1);
            const string g = "<color=#FFD95A>";
            GUI.Label(new Rect(r.x + 40, r.y + 75, r.width - 80, 470),
                $"Turn-based 1v1 duel on a {N}x{N} arena. Each turn: you act, the rival wizard acts, then all imps act. " +
                "Both wizards gain +1 mana per turn (max 6).\n\n" +
                g + "Move</color> (free) - click a glowing tile next to you (8 directions).\n" +
                g + "[1] Fireball</color> (2 mana) - hits the first thing in a straight line: 3 damage to a wizard, 2 to an imp, smashes a wall.\n" +
                g + "[2] Stone Wall</color> (1 mana) - a wall within 2 tiles, lasts 3 turns, blocks fireballs and paths.\n" +
                g + "[3] Blink</color> (2 mana) - teleport up to 3 tiles away.\n" +
                g + "[4] Summon Imp</color> (3 mana) - a 3 HP imp that hunts the rival and claws (1 dmg) the turn it arrives. Max 2.\n" +
                g + "[Space] Wait</color> - skip your action.   Right-click / Esc: cancel spell.   Esc: pause.\n\n" +
                "<color=#FF6A55>Red tiles</color> are the rival's fireball lines - don't end your turn on one! [D] toggles them.\n" +
                "Hover over any spell, wizard, imp or wall for details.\n\n" +
                $"Win by bringing the rival to 0 HP. At turn {BoardState.MaxTurns} the wizard with more HP wins.\n" +
                $"Score = 100 x HP left + 50 x imps alive + 10 x turns under {BoardState.MaxTurns}, x level multiplier.",
                new GUIStyle(sLabel) { fontSize = 16 });
            if (Btn(new Rect(r.x + r.width / 2 - 100, r.yMax - 66, 200, 46), "Back")) Go(Scr.Title);
        }

        void DrawLevels()
        {
            Dim(0.6f);
            GUI.Label(new Rect(0, 60, W, 60), "CHOOSE YOUR LEVEL", sH1);
            string[] desc =
            {
                "Thinks 1 move ahead and blunders often. 8 HP, no imps. Open arena. Score x1",
                "Thinks 3 moves ahead and rarely blunders. 10 HP, up to 1 imp. Four pillars. Score x1.5",
                "Thinks 5 moves ahead and never blunders. 12 HP, up to 2 imps. Eight pillars. Score x2",
            };
            float w = 340, gap = 30, x0 = W / 2 - (3 * w + 2 * gap) / 2;
            for (int i = 0; i < 3; i++)
            {
                var r = new Rect(x0 + i * (w + gap), 170, w, 330);
                PanelBox(r);
                Rect(new Rect(r.x + 6, r.y + 6, r.width - 12, 4), i == 0 ? ColImpP : i == 1 ? Gold : ColRival);
                GUI.Label(new Rect(r.x, r.y + 22, w, 30), $"LEVEL {i + 1}", sCenter);
                GUI.Label(new Rect(r.x, r.y + 52, w, 50), LevelNames[i].ToUpper(), new GUIStyle(sH1) { fontSize = 28 });
                GUI.Label(new Rect(r.x + 20, r.y + 110, w - 40, 120), desc[i], sCenter);
                if ((cleared & (1 << i)) != 0) GUI.Label(new Rect(r.x, r.y + 225, w, 30), "* CLEARED *", new GUIStyle(sCenter) { normal = { textColor = Gold } });
                if (Btn(new Rect(r.x + 40, r.yMax - 70, w - 80, 50), "Duel!")) StartLevel(i);
            }
            if (Btn(new Rect(W / 2 - 100, 560, 200, 48), "Back")) Go(Scr.Title);
        }

        void WizardStats(float x, float y, int s, string name)
        {
            GUI.Label(new Rect(x, y, 300, 28), name, sH2);
            var r = new Rect(x, y + 30, 296, 22);
            float max = board.maxHp[s], frac = board.hp[s] / max, trail = shownHp[s] / max;
            Rect(r, new Color(0, 0, 0, 0.6f));
            if (trail > frac) Rect(new Rect(r.x + 2, r.y + 2, (r.width - 4) * Mathf.Clamp01(trail), r.height - 4), new Color(1f, 0.9f, 0.6f, 0.9f));
            Rect(new Rect(r.x + 2, r.y + 2, (r.width - 4) * Mathf.Clamp01(frac), r.height - 4), s == 0 ? ColPlayer : ColRival);
            GUI.Label(new Rect(x + 8, y + 31, 290, 22), $"HP {board.hp[s]} / {board.maxHp[s]}", sSmall);
            for (int m = 0; m < BoardState.MaxMana; m++)
                Rect(new Rect(x + m * 34, y + 58, 28, 14), m < board.mana[s] ? new Color(0.4f, 0.8f, 1f) : new Color(1, 1, 1, 0.12f));
            GUI.Label(new Rect(x + 210, y + 53, 100, 24), $"Mana {board.mana[s]}", sSmall);
        }

        void DrawHud()
        {
            string rival = "The " + LevelNames[level];
            // ---- left panel: stats + spells
            PanelBox(new Rect(10, 10, 320, 700));
            float x = 22, y = 20;
            GUI.Label(new Rect(x, y, 300, 26), $"Level {level + 1}: {LevelNames[level]}    Turn {Mathf.Min(board.turn, BoardState.MaxTurns)}/{BoardState.MaxTurns}", sSmall);
            y += 30;
            WizardStats(x, y, 0, "YOU"); y += 88;
            WizardStats(x, y, 1, rival.ToUpper()); y += 90;
            GUI.Label(new Rect(x, y, 300, 26), $"Score if you win now: {ComputeScore(true)}", sSmall); y += 24;
            GUI.Label(new Rect(x, y, 300, 26), $"High score: {(LoadScores().Count > 0 ? ScoreOf(LoadScores()[0]) : 0)}", sSmall); y += 32;

            GUI.Label(new Rect(x, y, 300, 28), "SPELLS", sH2); y += 30;
            bool canAct = phase == Phase.PlayerInput && !paused && scr == Scr.Duel;
            SpellButton(ref y, ActType.Move, "[M] Move (free)", canAct,
                "Step one tile in any of the 8 directions. Green tiles show where you can go.");
            SpellButton(ref y, ActType.Fireball, "[1] Fireball - 2 mana", canAct && board.mana[0] >= 2,
                "Flies in a straight line and hits the first thing in its path: 3 damage to a wizard, 2 to an imp, or smashes a stone wall.");
            SpellButton(ref y, ActType.Wall, "[2] Stone Wall - 1 mana", canAct && board.mana[0] >= 1,
                "Raise a wall up to 2 tiles away. Blocks fireballs and movement for 3 turns.");
            SpellButton(ref y, ActType.Blink, "[3] Blink - 2 mana", canAct && board.mana[0] >= 2,
                "Teleport to an empty tile 2-3 tiles away - great for escaping a fireball line.");
            SpellButton(ref y, ActType.Summon, $"[4] Imp - 3 mana ({board.ImpCount(0)}/2)", canAct && board.mana[0] >= 3 && board.ImpCount(0) < 2,
                "Summon a 3 HP imp next to you. It hunts the rival with A* and claws for 1 damage. An FSM decides when it attacks, flees or guards you.");
            GUI.enabled = canAct;
            if (Btn(new Rect(x - 2, y, 300, 38), "[Space] Wait", sBtn, "Skip your action and save mana (+1 at the end of the round).")) Select(ActType.Pass);
            GUI.enabled = true;
            y += 46;
            if (Btn(new Rect(x - 2, y, 300, 32), showDanger ? "[D] Danger lines: ON" : "[D] Danger lines: OFF", sBtn,
                "Shade every tile the rival could fireball next turn.")) ToggleDanger();
            y += 40;
            GUI.Label(new Rect(x, y, 300, 26), "Esc: pause   Right-click: cancel", sSmall);

            // ---- right panel: log, rival's mind, imp FSM states
            float rx = W - 330;
            PanelBox(new Rect(rx, 10, 320, 700));
            GUI.Label(new Rect(rx + 12, 20, 300, 28), "DUEL LOG", sH2);
            int start = log.Count; float used = 0;
            while (start > 0)
            {
                float lh = sSmall.CalcHeight(new GUIContent(log[start - 1]), 296) + 3;
                if (used + lh > 270) break;
                used += lh; start--;
            }
            float ly = 50;
            for (int i = start; i < log.Count; i++)
            {
                var c = GUI.color;
                GUI.color = new Color(1, 1, 1, i == log.Count - 1 ? 1f : 0.7f);
                float lh = sSmall.CalcHeight(new GUIContent(log[i]), 296);
                GUI.Label(new Rect(rx + 12, ly, 296, lh), log[i], sSmall);
                GUI.color = c;
                ly += lh + 3;
            }

            float my = 335;
            Rect(new Rect(rx + 12, my - 8, 296, 2), new Color(0.72f, 0.57f, 0.28f, 0.5f));
            GUI.Label(new Rect(rx + 12, my, 300, 28), "RIVAL'S MIND (minimax)", sH2); my += 30;
            GUI.Label(new Rect(rx + 12, my, 296, 170), MindText(), sSmall);

            float iy = 530;
            Rect(new Rect(rx + 12, iy - 8, 296, 2), new Color(0.72f, 0.57f, 0.28f, 0.5f));
            GUI.Label(new Rect(rx + 12, iy, 300, 28), "IMPS (FSM state)", sH2); iy += 30;
            if (board.imps.Count == 0) GUI.Label(new Rect(rx + 12, iy, 296, 24), "none", sSmall);
            foreach (var imp in board.imps)
            {
                GUI.Label(new Rect(rx + 12, iy, 296, 24), $"{(imp.owner == 0 ? "Your" : LevelNames[level] + "'s")} imp #{imp.id}: {imp.mode}  ({imp.hp} HP)", sSmall);
                iy += 24;
            }

            // ---- top status line
            string status = phase == Phase.GameOver ? "" :
                rivalThinking ? $"{rival} is thinking..." :
                phase == Phase.Busy ? "..." :
                selected == ActType.Move ? "Your turn - click a green tile to move, or pick a spell" :
                selected == ActType.Fireball ? "Fireball - click any orange tile to choose a direction" :
                $"{SpellName(selected)} - click a highlighted tile";
            var st = sCenter;
            if (phase == Phase.PlayerInput && hoverTile >= 0 && hiR[hoverTile].enabled &&
                (selected == ActType.Move || selected == ActType.Blink) && Exposed(hoverTile % N, hoverTile / N))
            {
                status = $"Careful: the {LevelNames[level]} could fireball you on that tile!";
                st = new GUIStyle(sCenter) { normal = { textColor = new Color(1f, 0.45f, 0.35f) } };
            }
            GUI.Label(new Rect(340, 10, W - 680, 30), status, st);

            // ---- tooltip: hovered button first, otherwise whatever is under the mouse on the board
            string tip = GUI.tooltip;
            if (string.IsNullOrEmpty(tip) && hoverTile >= 0 && phase != Phase.GameOver) tip = TileInfo(hoverTile);
            if (!string.IsNullOrEmpty(tip) && !paused && scr == Scr.Duel) DrawTip(tip);
        }

        string MindText()
        {
            if (rivalThinking) return $"Searching with alpha-beta pruning,\nup to {ai.maxDepth} plies deep...";
            if (ai == null || ai.LastMoves == 0) return "Waiting for your first move.";
            string chose = rivalPlan.Length > 0 ? $"Chose: <color=#FFD95A>{rivalPlan}</color>\n" : "";
            if (ai.LastBlunder) return chose + $"<color=#FF6A55>Blundered!</color> Picked a random move instead of searching ({Blunder[level] * 100:0}% chance on this level).";
            string eval = ai.LastEval > 50000 ? "it sees a forced win!" : ai.LastEval < -50000 ? "it sees a forced loss" :
                $"{(ai.LastEval >= 0 ? "+" : "")}{ai.LastEval / 100f:0.0} HP in its favour";
            return chose +
                   $"Looked {ai.LastDepth} of {ai.maxDepth} plies ahead\n" +
                   $"{ai.LastNodes:N0} positions in {ai.LastMs / 1000f:0.00} s\n" +
                   $"{ai.LastMoves} legal moves at the root\n" +
                   $"Evaluation: {eval}";
        }

        static string ModeText(ImpMode m) =>
            m == ImpMode.Seek ? "hunting the nearest enemy (A*)" :
            m == ImpMode.Attack ? "clawing an adjacent enemy" :
            m == ImpMode.Flee ? "badly hurt, running away" : "guarding its wounded master";

        string TileInfo(int i)
        {
            int x = i % N, y = i / N;
            const string g = "<color=#FFD95A>";
            int s = board.WizardAt(x, y);
            if (s == 0) return $"{g}You</color>\n{board.hp[0]}/{board.maxHp[0]} HP, {board.mana[0]} mana, {board.ImpCount(0)} imp(s)";
            if (s == 1) return $"{g}The {LevelNames[level]}</color>\n{board.hp[1]}/{board.maxHp[1]} HP, {board.mana[1]} mana\nThinks {Depth[level]} move(s) ahead";
            var imp = board.ImpAt(x, y);
            if (imp != null)
                return $"{g}{(imp.owner == 0 ? "Your" : "The " + LevelNames[level] + "'s")} imp</color>  {imp.hp}/{BoardState.ImpHp} HP\nFSM state: {imp.mode} - {ModeText(imp.mode)}";
            int w = board.walls[i];
            if (w >= BoardState.Pillar) return $"{g}Pillar</color>\nBlocks movement and fireballs. Indestructible.";
            if (w > 0) return $"{g}Stone wall</color>\nCrumbles in {w} turn(s). A fireball smashes it.";
            if (dangerR[i].enabled) return $"<color=#FF6A55>Danger</color>\nThe {LevelNames[level]} could fireball this tile next turn.";
            return null;
        }

        void DrawTip(string tip)
        {
            var content = new GUIContent(tip);
            float w = 290, h = sTip.CalcHeight(content, w);
            var m = rawMouse / S;
            float x = m.x + 18, y = m.y + 20;
            if (x + w > W - 6) x = m.x - w - 12;
            if (y + h > 714) y = m.y - h - 10;
            GUI.Label(new Rect(x, y, w, h), content, sTip);
        }

        void SpellButton(ref float y, ActType t, string label, bool enabled, string tip)
        {
            GUI.enabled = enabled;
            if (Btn(new Rect(20, y, 300, 40), label, selected == t && phase == Phase.PlayerInput ? sBtnSel : sBtn, tip))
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
            Panel(580, 470, out var r);
            var st = new GUIStyle(sTitle) { fontSize = 52 };
            st.normal.textColor = lastWon ? Gold : ColRival;
            GUI.Label(new Rect(r.x, r.y + 20, r.width, 70), resultTitle, st);
            string sub = lastWon ? $"You defeated the {LevelNames[level]}!" :
                resultTitle == "DRAW" ? $"Turn {BoardState.MaxTurns} reached with equal HP." : "Your wizard has fallen.";
            GUI.Label(new Rect(r.x, r.y + 95, r.width, 30), sub, sCenter);
            string breakdown = lastWon
                ? $"HP left {board.hp[0]} x 100   +   imps {board.ImpCount(0)} x 50   +   turns under {BoardState.MaxTurns}: {Mathf.Max(0, BoardState.MaxTurns - board.turn)} x 10\nx {Mult[level]} ({LevelNames[level]})"
                : $"Damage dealt {board.maxHp[1] - board.hp[1]} x 25  x {Mult[level]}";
            GUI.Label(new Rect(r.x + 20, r.y + 132, r.width - 40, 60), breakdown, new GUIStyle(sSmall) { alignment = TextAnchor.MiddleCenter });
            GUI.Label(new Rect(r.x, r.y + 195, r.width, 50), $"SCORE: {lastScore}", new GUIStyle(sH1) { fontSize = 34 });
            if (newHigh) GUI.Label(new Rect(r.x, r.y + 240, r.width, 30), "* NEW HIGH SCORE *", new GUIStyle(sCenter) { normal = { textColor = Gold } });

            float bw = 230, x1 = r.x + 50, x2 = r.xMax - 50 - bw, y = r.y + 290;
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
            GUI.Label(new Rect(r.x, r.y + 65, r.width, 26), "Top 5 duels - thanks for playing the beta!", sCenter);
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
            Panel(700, 560, out var r);
            GUI.Label(new Rect(r.x, r.y + 15, r.width, 50), "CREDITS", sH1);
            GUI.Label(new Rect(r.x + 40, r.y + 80, r.width - 80, 390),
                "Wizard Duel Arena - CS 481 Final Project (Beta)\n\n" +
                "Design & development: the CS 481 student team of one\n" +
                "AI: alpha-beta minimax rival, FSM imps with A* pathfinding\n\n" +
                "Character art: Wizard Pack and Evil Wizard by LuizMelo (CC0)\n" +
                "Imp sprite sheet (itch.io)\n" +
                "Tiles, fonts and sound effects: Kenney.nl (CC0) -\n" +
                "Tiny Dungeon, Kenney Fonts, RPG Audio, Impact Sounds, Interface Sounds\n" +
                "Music and fireball sound: synthesized in code\n\n" +
                "Built with Unity 6.", new GUIStyle(sCenter) { fontSize = 16 });
            if (Btn(new Rect(r.x + r.width / 2 - 100, r.yMax - 70, 200, 48), "Back")) Go(Scr.Title);
        }
    }
}
