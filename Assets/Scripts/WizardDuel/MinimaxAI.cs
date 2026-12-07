using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace WizardDuel
{
    /// <summary>Alpha-beta minimax rival with iterative deepening and a time cap.
    /// Imps are simulated with the cheap deterministic step so the tree stays two-player.
    /// Safe to run on a worker thread (touches no Unity API).</summary>
    public class MinimaxAI
    {
        public int maxDepth = 3;       // plies
        public double blunder = 0.1;   // chance to play a random move
        public int timeMs = 900;

        const float Win = 100000f;
        readonly Random rng = new Random();
        readonly Stopwatch sw = new Stopwatch();
        bool abort;
        int nodes;

        // ---- stats from the last Choose(), shown in the "rival's mind" panel ----
        public int LastDepth, LastNodes, LastMoves;
        public long LastMs;
        public float LastEval;
        public bool LastBlunder;

        public GameAction Choose(BoardState root)
        {
            var acts = new List<GameAction>();
            root.LegalActions(1, acts);
            LastMoves = acts.Count; LastDepth = 0; LastNodes = 0; LastMs = 0; LastBlunder = false;
            LastEval = Evaluate(root);
            if (acts.Count == 1) return acts[0];

            if (rng.NextDouble() < blunder)
            {
                LastBlunder = true;
                return acts[rng.Next(acts.Count - 1)]; // anything but Pass
            }

            sw.Restart(); nodes = 0;
            GameAction best = acts[0];
            for (int depth = 1; depth <= maxDepth; depth++)
            {
                abort = false;
                // search previous best first for better pruning
                acts.Sort((a, b) => (a.Equals(best) ? 0 : 1).CompareTo(b.Equals(best) ? 0 : 1));
                float alpha = float.NegativeInfinity, bestVal = float.NegativeInfinity;
                GameAction bestHere = best;
                foreach (var a in acts)
                {
                    var c = root.Clone();
                    c.Apply(1, a, null, null);
                    if (!c.IsOver) c.EndRound(false, null, null);
                    float v = Search(c, depth - 1, alpha, float.PositiveInfinity, 0);
                    if (abort) break;
                    // small random tiebreak so the rival isn't fully predictable
                    v += (float)rng.NextDouble() * 0.5f;
                    if (v > bestVal) { bestVal = v; bestHere = a; }
                    if (v > alpha) alpha = v;
                }
                if (abort) break;
                best = bestHere;
                LastDepth = depth; LastEval = bestVal;
                if (bestVal > Win / 2) break; // found a forced win
            }
            LastNodes = nodes; LastMs = sw.ElapsedMilliseconds;
            return best;
        }

        float Search(BoardState s, int depth, float alpha, float beta, int side)
        {
            if ((++nodes & 127) == 0 && sw.ElapsedMilliseconds > timeMs) abort = true;
            if (abort) return 0;
            if (s.IsOver || depth == 0) return Evaluate(s, depth, side);

            var acts = new List<GameAction>(64);
            s.LegalActions(side, acts);
            if (side == 1)
            {
                float best = float.NegativeInfinity;
                foreach (var a in acts)
                {
                    var c = s.Clone();
                    c.Apply(1, a, null, null);
                    if (!c.IsOver) c.EndRound(false, null, null);
                    float v = Search(c, depth - 1, alpha, beta, 0);
                    if (v > best) best = v;
                    if (best > alpha) alpha = best;
                    if (alpha >= beta || abort) break;
                }
                return best;
            }
            else
            {
                float best = float.PositiveInfinity;
                foreach (var a in acts)
                {
                    var c = s.Clone();
                    c.Apply(0, a, null, null);
                    float v = Search(c, depth - 1, alpha, beta, 1);
                    if (v < best) best = v;
                    if (best < beta) beta = best;
                    if (alpha >= beta || abort) break;
                }
                return best;
            }
        }

        /// <summary>Score from the rival's point of view. toMove (0/1) is whose action comes next, or -1 if unknown:
        /// an open fireball line for the side about to act is almost a sure 3 damage, so it is weighted far more.</summary>
        public static float Evaluate(BoardState s, int depthLeft = 0, int toMove = -1)
        {
            if (s.IsOver)
            {
                int w = s.Winner;
                if (w == 1) return Win + depthLeft;
                if (w == 0) return -Win - depthLeft;
            }
            float v = (s.hp[1] - s.hp[0]) * 100f;
            v += (s.mana[1] - s.mana[0]) * 8f;
            foreach (var i in s.imps) v += (i.owner == 1 ? 1 : -1) * (40f + i.hp * 5f);
            if (s.mana[1] >= 2 && s.HasShot(1)) v += toMove == 1 ? 220f : 30f;
            if (s.mana[0] >= 2 && s.HasShot(0)) v -= toMove == 0 ? 220f : 45f;
            // rival prefers keeping some distance (fireball range) but not hugging walls/corners
            int cx = Math.Abs(2 * s.wx[1] - (BoardState.N - 1)), cy = Math.Abs(2 * s.wy[1] - (BoardState.N - 1));
            v -= (cx + cy) * 1.5f;
            return v;
        }
    }
}
