using System;
using System.Collections.Generic;

namespace WizardDuel
{
    /// <summary>8-way A* with an octile heuristic. Walls, wizards and imps block (except the goal tile);
    /// tiles in the given danger map (enemy fireball lines) cost +3.</summary>
    public static class Pathfinder
    {
        const float Diag = 1.41421356f;

        static float Octile(int dx, int dy)
        {
            dx = Math.Abs(dx); dy = Math.Abs(dy);
            return (dx + dy) + (Diag - 2f) * Math.Min(dx, dy);
        }

        /// <summary>Returns tile indices (y*N+x) from the first step to the goal, or null if unreachable.</summary>
        public static List<int> FindPath(BoardState b, int sx, int sy, int gx, int gy, bool[] danger)
        {
            const int N = BoardState.N;
            int start = sy * N + sx, goal = gy * N + gx;
            var g = new float[N * N];
            var parent = new int[N * N];
            var open = new bool[N * N];
            var closed = new bool[N * N];
            for (int i = 0; i < g.Length; i++) { g[i] = float.MaxValue; parent[i] = -1; }
            g[start] = 0; open[start] = true;

            while (true)
            {
                int cur = -1; float best = float.MaxValue;
                for (int i = 0; i < open.Length; i++)
                {
                    if (!open[i]) continue;
                    float f = g[i] + Octile(i % N - gx, i / N - gy);
                    if (f < best) { best = f; cur = i; }
                }
                if (cur < 0) return null;
                if (cur == goal) break;
                open[cur] = false; closed[cur] = true;
                int cx = cur % N, cy = cur / N;
                for (int d = 0; d < 8; d++)
                {
                    int nx = cx + BoardState.DX[d], ny = cy + BoardState.DY[d];
                    if (!BoardState.In(nx, ny)) continue;
                    int n = ny * N + nx;
                    if (closed[n]) continue;
                    if (n != goal && b.Occupied(nx, ny)) continue;
                    float step = (BoardState.DX[d] != 0 && BoardState.DY[d] != 0) ? Diag : 1f;
                    if (danger != null && danger[n]) step += 3f;
                    if (g[cur] + step < g[n]) { g[n] = g[cur] + step; parent[n] = cur; open[n] = true; }
                }
            }

            var path = new List<int>();
            for (int c = goal; c != start; c = parent[c]) path.Add(c);
            path.Reverse();
            return path;
        }
    }
}
