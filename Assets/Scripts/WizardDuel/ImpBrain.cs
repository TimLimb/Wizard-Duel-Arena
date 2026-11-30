using System.Collections.Generic;

namespace WizardDuel
{
    /// <summary>Imp finite state machine.
    /// Seek -> Attack (enemy adjacent); Seek -> Guard (master &lt;= 4 HP);
    /// Attack -> Flee (imp at 1 HP); Flee -> Seek (no enemy within 2); Guard -> Seek (master &gt; 4 HP).
    /// precise = use A* (real game); otherwise a cheap greedy step (inside the minimax search).</summary>
    public static class ImpBrain
    {
        public const int SeekSpeed = 2; // tiles per turn while hunting

        public static void ActAll(BoardState b, bool precise, List<FxEvent> fx, List<string> log)
        {
            var snapshot = new List<ImpData>(b.imps);
            foreach (var imp in snapshot)
            {
                if (imp.hp <= 0 || !b.imps.Contains(imp)) continue;
                if (b.hp[0] <= 0 || b.hp[1] <= 0) return;
                Act(b, imp, precise, fx, log);
            }
        }

        static bool AdjacentEnemy(BoardState b, ImpData imp, out int wizard, out ImpData enemyImp)
        {
            int foe = 1 - imp.owner;
            wizard = -1; enemyImp = null;
            if (BoardState.Cheb(imp.x, imp.y, b.wx[foe], b.wy[foe]) == 1) { wizard = foe; return true; }
            foreach (var o in b.imps)
                if (o.owner == foe && BoardState.Cheb(imp.x, imp.y, o.x, o.y) == 1) { enemyImp = o; return true; }
            return false;
        }

        static bool EnemyWithin(BoardState b, ImpData imp, int r)
        {
            int foe = 1 - imp.owner;
            if (BoardState.Cheb(imp.x, imp.y, b.wx[foe], b.wy[foe]) <= r) return true;
            foreach (var o in b.imps)
                if (o.owner == foe && BoardState.Cheb(imp.x, imp.y, o.x, o.y) <= r) return true;
            return false;
        }

        static void Act(BoardState b, ImpData imp, bool precise, List<FxEvent> fx, List<string> log)
        {
            int me = imp.owner, foe = 1 - me;
            bool adj = AdjacentEnemy(b, imp, out int wiz, out ImpData target);
            if (b.hp[0] <= 0 || b.hp[1] <= 0) return;
            int masterHp = b.hp[me];

            // --- transitions ---
            switch (imp.mode)
            {
                case ImpMode.Seek:
                    if (adj) imp.mode = ImpMode.Attack;
                    else if (masterHp <= 4) imp.mode = ImpMode.Guard;
                    break;
                case ImpMode.Attack:
                    if (imp.hp <= 1) imp.mode = ImpMode.Flee;
                    else if (!adj) imp.mode = masterHp <= 4 ? ImpMode.Guard : ImpMode.Seek;
                    break;
                case ImpMode.Flee:
                    if (!EnemyWithin(b, imp, 2)) imp.mode = ImpMode.Seek;
                    break;
                case ImpMode.Guard:
                    if (masterHp > 4) imp.mode = ImpMode.Seek;
                    break;
            }

            // --- behaviour ---
            switch (imp.mode)
            {
                case ImpMode.Attack:
                    Attack(b, imp, wiz, target, fx, log);
                    break;
                case ImpMode.Guard:
                    if (adj) Attack(b, imp, wiz, target, fx, log);
                    else
                    {
                        if (BoardState.Cheb(imp.x, imp.y, b.wx[me], b.wy[me]) > 1) StepToward(b, imp, b.wx[me], b.wy[me], precise, fx);
                        // a guard that ends up next to an attacker strikes immediately
                        if (AdjacentEnemy(b, imp, out wiz, out target)) Attack(b, imp, wiz, target, fx, log);
                    }
                    break;
                case ImpMode.Flee:
                    Flee(b, imp, fx);
                    break;
                default: // Seek: dash up to 2 tiles, and pounce in the same turn if we arrive next to an enemy
                    for (int step = 0; step < SeekSpeed; step++)
                    {
                        if (AdjacentEnemy(b, imp, out wiz, out target)) break;
                        StepToward(b, imp, b.wx[foe], b.wy[foe], precise, fx);
                    }
                    if (AdjacentEnemy(b, imp, out wiz, out target))
                    {
                        imp.mode = ImpMode.Attack;
                        Attack(b, imp, wiz, target, fx, log);
                    }
                    break;
            }
        }

        static void Attack(BoardState b, ImpData imp, int wiz, ImpData target, List<FxEvent> fx, List<string> log)
        {
            if (wiz >= 0)
            {
                b.hp[wiz] = System.Math.Max(0, b.hp[wiz] - BoardState.ImpDmg);
                fx?.Add(new FxEvent(FxType.ImpAttack, imp.x, imp.y, b.wx[wiz], b.wy[wiz]));
                log?.Add(b.Whose(imp.owner) + " imp clawed " + b.Who(wiz, false) + "!");
            }
            else if (target != null)
            {
                target.hp -= BoardState.ImpDmg;
                fx?.Add(new FxEvent(FxType.ImpAttack, imp.x, imp.y, target.x, target.y));
                if (target.hp <= 0) { b.imps.Remove(target); log?.Add(b.Whose(imp.owner) + " imp slew " + b.Whose(target.owner, false) + " imp!"); }
                else log?.Add(b.Whose(imp.owner) + " imp clawed " + b.Whose(target.owner, false) + " imp.");
            }
        }

        static void MoveTo(BoardState b, ImpData imp, int nx, int ny, List<FxEvent> fx)
        {
            fx?.Add(new FxEvent(FxType.ImpMove, imp.x, imp.y, nx, ny));
            imp.x = nx; imp.y = ny;
        }

        static readonly bool[] danger = new bool[BoardState.N * BoardState.N];

        static void StepToward(BoardState b, ImpData imp, int gx, int gy, bool precise, List<FxEvent> fx)
        {
            if (precise)
            {
                b.FireLines(1 - imp.owner, danger);
                var path = Pathfinder.FindPath(b, imp.x, imp.y, gx, gy, danger);
                if (path == null || path.Count < 2) return; // unreachable, or already adjacent
                MoveTo(b, imp, path[0] % BoardState.N, path[0] / BoardState.N, fx);
            }
            else
            {
                int best = BoardState.Cheb(imp.x, imp.y, gx, gy), bx = -1, by = -1;
                for (int d = 0; d < 8; d++)
                {
                    int nx = imp.x + BoardState.DX[d], ny = imp.y + BoardState.DY[d];
                    if (!BoardState.In(nx, ny) || b.Occupied(nx, ny)) continue;
                    int dist = BoardState.Cheb(nx, ny, gx, gy);
                    if (dist < best) { best = dist; bx = nx; by = ny; }
                }
                if (bx >= 0) MoveTo(b, imp, bx, by, fx);
            }
        }

        static void Flee(BoardState b, ImpData imp, List<FxEvent> fx)
        {
            int foe = 1 - imp.owner;
            int best = BoardState.Cheb(imp.x, imp.y, b.wx[foe], b.wy[foe]), bx = -1, by = -1;
            for (int d = 0; d < 8; d++)
            {
                int nx = imp.x + BoardState.DX[d], ny = imp.y + BoardState.DY[d];
                if (!BoardState.In(nx, ny) || b.Occupied(nx, ny)) continue;
                int dist = BoardState.Cheb(nx, ny, b.wx[foe], b.wy[foe]);
                if (dist > best) { best = dist; bx = nx; by = ny; }
            }
            if (bx >= 0) MoveTo(b, imp, bx, by, fx);
        }
    }
}
