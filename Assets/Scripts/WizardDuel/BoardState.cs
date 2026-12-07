using System;
using System.Collections.Generic;

namespace WizardDuel
{
    public enum ActType { Move, Fireball, Wall, Blink, Summon, Pass }
    public enum ImpMode { Seek, Attack, Flee, Guard }
    public enum FxType { Move, Fireball, Wall, Blink, Summon, ImpMove, ImpAttack }

    public struct GameAction
    {
        public ActType type;
        public int x, y; // target tile; for Fireball this is the direction (dx, dy)

        public GameAction(ActType t, int x, int y) { type = t; this.x = x; this.y = y; }

        public static readonly int[] Cost = { 0, 2, 1, 2, 3, 0 };
    }

    public class ImpData
    {
        public int id, x, y, hp, owner;
        public ImpMode mode;
        public ImpData Clone() => (ImpData)MemberwiseClone();
    }

    public struct FxEvent
    {
        public FxType type;
        public int fx, fy, tx, ty;
        public FxEvent(FxType t, int fx, int fy, int tx, int ty) { type = t; this.fx = fx; this.fy = fy; this.tx = tx; this.ty = ty; }
    }

    /// <summary>Plain, cloneable game state shared by the game and the minimax search.
    /// Side 0 = player, side 1 = rival.</summary>
    public class BoardState
    {
        public const int N = 16, MaxTurns = 60, MaxMana = 6, Pillar = 1000;
        public const int FireballDmg = 3, FireballImpDmg = 2, ImpDmg = 1, ImpHp = 3, WallTurns = 3, WallRange = 2, BlinkRange = 3;

        public static readonly int[] DX = { 1, 1, 0, -1, -1, -1, 0, 1 };
        public static readonly int[] DY = { 0, 1, 1, 1, 0, -1, -1, -1 };

        public int[] hp = new int[2], maxHp = new int[2], mana = new int[2];
        public int[] wx = new int[2], wy = new int[2], impCap = new int[2];
        public int[] walls = new int[N * N]; // turns remaining; >= Pillar means indestructible pillar
        public List<ImpData> imps = new List<ImpData>();
        public int turn = 1, nextImpId = 1;
        public string rivalName = "Rival"; // e.g. "Archmage" — used in log messages

        public BoardState Clone()
        {
            var b = (BoardState)MemberwiseClone();
            b.hp = (int[])hp.Clone(); b.maxHp = (int[])maxHp.Clone(); b.mana = (int[])mana.Clone();
            b.wx = (int[])wx.Clone(); b.wy = (int[])wy.Clone(); b.impCap = (int[])impCap.Clone();
            b.walls = (int[])walls.Clone();
            b.imps = new List<ImpData>(imps.Count);
            foreach (var i in imps) b.imps.Add(i.Clone());
            return b;
        }

        public static bool In(int x, int y) => x >= 0 && y >= 0 && x < N && y < N;
        public static int Cheb(int ax, int ay, int bx, int by) => Math.Max(Math.Abs(ax - bx), Math.Abs(ay - by));

        public int Wall(int x, int y) => walls[y * N + x];

        public ImpData ImpAt(int x, int y)
        {
            for (int i = 0; i < imps.Count; i++) if (imps[i].x == x && imps[i].y == y) return imps[i];
            return null;
        }

        public int WizardAt(int x, int y)
        {
            for (int s = 0; s < 2; s++) if (wx[s] == x && wy[s] == y) return s;
            return -1;
        }

        public bool Occupied(int x, int y) => Wall(x, y) > 0 || WizardAt(x, y) >= 0 || ImpAt(x, y) != null;

        public int ImpCount(int side)
        {
            int c = 0;
            foreach (var i in imps) if (i.owner == side) c++;
            return c;
        }

        public bool IsOver => hp[0] <= 0 || hp[1] <= 0 || turn > MaxTurns;

        /// <summary>0 = player wins, 1 = rival wins, -1 = no winner (yet / draw).</summary>
        public int Winner
        {
            get
            {
                if (hp[1] <= 0 && hp[0] > 0) return 0;
                if (hp[0] <= 0 && hp[1] > 0) return 1;
                if (hp[0] <= 0 && hp[1] <= 0) return -1;
                if (turn > MaxTurns) return hp[0] > hp[1] ? 0 : (hp[1] > hp[0] ? 1 : -1);
                return -1;
            }
        }

        public void LegalActions(int side, List<GameAction> list)
        {
            list.Clear();
            int x = wx[side], y = wy[side];
            if (mana[side] >= 2)
                for (int d = 0; d < 8; d++)
                    if (In(x + DX[d], y + DY[d])) list.Add(new GameAction(ActType.Fireball, DX[d], DY[d]));
            for (int d = 0; d < 8; d++)
            {
                int nx = x + DX[d], ny = y + DY[d];
                if (In(nx, ny) && !Occupied(nx, ny)) list.Add(new GameAction(ActType.Move, nx, ny));
            }
            if (mana[side] >= 3 && ImpCount(side) < impCap[side])
                for (int d = 0; d < 8; d++)
                {
                    int nx = x + DX[d], ny = y + DY[d];
                    if (In(nx, ny) && !Occupied(nx, ny)) list.Add(new GameAction(ActType.Summon, nx, ny));
                }
            if (mana[side] >= 1)
                for (int ty = y - WallRange; ty <= y + WallRange; ty++)
                    for (int tx = x - WallRange; tx <= x + WallRange; tx++)
                        if (In(tx, ty) && !Occupied(tx, ty)) list.Add(new GameAction(ActType.Wall, tx, ty));
            if (mana[side] >= 2)
                for (int ty = y - BlinkRange; ty <= y + BlinkRange; ty++)
                    for (int tx = x - BlinkRange; tx <= x + BlinkRange; tx++)
                        if (In(tx, ty) && Cheb(x, y, tx, ty) >= 2 && !Occupied(tx, ty)) list.Add(new GameAction(ActType.Blink, tx, ty));
            list.Add(new GameAction(ActType.Pass, 0, 0));
        }

        static void Log(List<string> log, string s) { if (log != null) log.Add(s); }
        static void Fx(List<FxEvent> fx, FxEvent e) { if (fx != null) fx.Add(e); }
        /// <summary>Subject name: "You" / "The Archmage" (lowercase "you" / "the Archmage" mid-sentence).</summary>
        public string Who(int side, bool start = true) =>
            side == 0 ? (start ? "You" : "you") : (start ? "The " : "the ") + rivalName;

        /// <summary>Possessive: "Your" / "The Archmage's".</summary>
        public string Whose(int side, bool start = true) =>
            side == 0 ? (start ? "Your" : "your") : (start ? "The " : "the ") + rivalName + "'s";

        public void Apply(int side, GameAction a, List<FxEvent> fx, List<string> log)
        {
            mana[side] -= GameAction.Cost[(int)a.type];
            int ox = wx[side], oy = wy[side];
            switch (a.type)
            {
                case ActType.Move:
                    wx[side] = a.x; wy[side] = a.y;
                    Fx(fx, new FxEvent(FxType.Move, ox, oy, a.x, a.y));
                    break;
                case ActType.Fireball:
                    CastFireball(side, a.x, a.y, fx, log);
                    break;
                case ActType.Wall:
                    walls[a.y * N + a.x] = WallTurns;
                    Fx(fx, new FxEvent(FxType.Wall, ox, oy, a.x, a.y));
                    Log(log, Who(side) + " raised a stone wall.");
                    break;
                case ActType.Blink:
                    wx[side] = a.x; wy[side] = a.y;
                    Fx(fx, new FxEvent(FxType.Blink, ox, oy, a.x, a.y));
                    Log(log, Who(side) + " blinked away.");
                    break;
                case ActType.Summon:
                    imps.Add(new ImpData { id = nextImpId++, x = a.x, y = a.y, hp = ImpHp, owner = side, mode = ImpMode.Seek });
                    Fx(fx, new FxEvent(FxType.Summon, ox, oy, a.x, a.y));
                    Log(log, Who(side) + " summoned an imp!");
                    break;
                case ActType.Pass:
                    Log(log, Who(side) + " waited.");
                    break;
            }
        }

        void CastFireball(int side, int dx, int dy, List<FxEvent> fx, List<string> log)
        {
            int sx = wx[side], sy = wy[side];
            int x = sx + dx, y = sy + dy;
            while (In(x, y))
            {
                int w = Wall(x, y);
                if (w > 0)
                {
                    Fx(fx, new FxEvent(FxType.Fireball, sx, sy, x, y));
                    if (w < Pillar) { walls[y * N + x] = 0; Log(log, Whose(side) + " fireball smashed a wall."); }
                    else Log(log, Whose(side) + " fireball hit a pillar.");
                    return;
                }
                int wz = WizardAt(x, y);
                if (wz >= 0)
                {
                    Fx(fx, new FxEvent(FxType.Fireball, sx, sy, x, y));
                    hp[wz] = Math.Max(0, hp[wz] - FireballDmg);
                    Log(log, Whose(side) + " fireball hit " + Who(wz, false) + " for " + FireballDmg + "!");
                    return;
                }
                var imp = ImpAt(x, y);
                if (imp != null)
                {
                    Fx(fx, new FxEvent(FxType.Fireball, sx, sy, x, y));
                    imp.hp -= FireballImpDmg;
                    string whoseImp = imp.owner == side ? (side == 0 ? "your own" : "its own") : Whose(imp.owner, false);
                    if (imp.hp <= 0) { imps.Remove(imp); Log(log, Whose(side) + " fireball destroyed " + whoseImp + " imp!"); }
                    else Log(log, Whose(side) + " fireball scorched " + whoseImp + " imp (" + imp.hp + " HP left).");
                    return;
                }
                x += dx; y += dy;
            }
            Fx(fx, new FxEvent(FxType.Fireball, sx, sy, x - dx, y - dy));
            Log(log, Whose(side) + " fireball missed.");
        }

        /// <summary>End of a full round: imps act, mana regen, walls crumble, turn advances.</summary>
        public void EndRound(bool precise, List<FxEvent> fx, List<string> log)
        {
            ImpBrain.ActAll(this, precise, fx, log);
            if (hp[0] <= 0 || hp[1] <= 0) return;
            for (int s = 0; s < 2; s++) mana[s] = Math.Min(MaxMana, mana[s] + 1);
            for (int i = 0; i < walls.Length; i++) if (walls[i] > 0 && walls[i] < Pillar) walls[i]--;
            turn++;
        }

        /// <summary>Marks every tile a fireball from 'side' could reach (including the first blocker).</summary>
        public void FireLines(int side, bool[] mark)
        {
            Array.Clear(mark, 0, mark.Length);
            for (int d = 0; d < 8; d++)
            {
                int x = wx[side] + DX[d], y = wy[side] + DY[d];
                while (In(x, y))
                {
                    mark[y * N + x] = true;
                    if (Occupied(x, y)) break;
                    x += DX[d]; y += DY[d];
                }
            }
        }

        /// <summary>True if 'side' has a clear fireball line to the enemy wizard.</summary>
        public bool HasShot(int side)
        {
            int foe = 1 - side;
            for (int d = 0; d < 8; d++)
            {
                int x = wx[side] + DX[d], y = wy[side] + DY[d];
                while (In(x, y))
                {
                    if (x == wx[foe] && y == wy[foe]) return true;
                    if (Occupied(x, y)) break;
                    x += DX[d]; y += DY[d];
                }
            }
            return false;
        }
    }
}
