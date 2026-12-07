using System.Collections.Generic;
using UnityEngine;

namespace WizardDuel
{
    /// <summary>Frame-by-frame animation for one character. Plays a looping base clip
    /// (idle / move) and one-shot clips (cast, fire, attack, hit, death) on top of it.</summary>
    public class SpriteAnim : MonoBehaviour
    {
        SpriteRenderer sr;
        Dictionary<string, Sprite[]> clips;
        string baseClip = "idle", cur;
        Sprite[] frames;
        float t, fps = 8f;
        bool oneShot, hold;
        int release;

        public bool Busy => oneShot;
        public bool Dead => hold && cur == "death";

        public void Init(SpriteRenderer r, Dictionary<string, Sprite[]> c, int releaseFrame)
        {
            sr = r; clips = c; release = releaseFrame;
            Begin("idle", BaseFps("idle"));
        }

        public bool Has(string n) => clips != null && clips.ContainsKey(n);

        /// <summary>Seconds from the start of a one-shot until the spell visibly leaves the caster.</summary>
        public float ReleaseTime(float f) => release / f;

        static float BaseFps(string n) => n == "move" ? 12f : 8f;

        void Begin(string n, float f)
        {
            cur = n; frames = clips[n]; fps = f; t = 0f;
            sr.sprite = frames[0];
        }

        public void SetBase(string n)
        {
            if (!Has(n)) n = "idle";
            if (baseClip == n) return;
            baseClip = n;
            if (!oneShot && !hold) Begin(n, BaseFps(n));
        }

        /// <summary>Play a one-shot; returns its length in seconds. holdLast freezes on the final frame (death).</summary>
        public float Play(string n, float f = 12f, bool holdLast = false)
        {
            if (!Has(n) || (hold && !holdLast)) return 0f;
            oneShot = true; hold = holdLast;
            Begin(n, f);
            return frames.Length / f;
        }

        public void ResetAnim()
        {
            oneShot = hold = false;
            baseClip = "idle";
            Begin("idle", BaseFps("idle"));
            sr.flipX = false;
        }

        public void Face(float dx)
        {
            if (dx > 0.01f) sr.flipX = false;
            else if (dx < -0.01f) sr.flipX = true;
        }

        void Update()
        {
            if (frames == null) return;
            t += Time.deltaTime;
            int i = (int)(t * fps);
            if (oneShot && i >= frames.Length)
            {
                if (hold) i = frames.Length - 1;
                else { oneShot = false; Begin(baseClip, BaseFps(baseClip)); i = 0; }
            }
            sr.sprite = frames[i % frames.Length];
        }

        // ------------------------------------------------------------ loading
        /// <summary>Slice horizontal strips Resources/Sprites/Anim/{folder}/{file}.png into clips.
        /// frameUnits = height of one frame in world units; pivot is normalised within a frame.
        /// Slicing uses the texture's actual size, so it survives a resize on import.</summary>
        public static Dictionary<string, Sprite[]> LoadStrips(string folder, (string clip, string file, int frames)[] strips,
                                                              float frameUnits, Vector2 pivot)
        {
            var d = new Dictionary<string, Sprite[]>();
            foreach (var s in strips)
            {
                var tex = Resources.Load<Texture2D>($"Sprites/Anim/{folder}/{s.file}");
                if (tex == null) continue;
                Prep(tex);
                float fw = tex.width / (float)s.frames, ppu = tex.height / frameUnits;
                var arr = new Sprite[s.frames];
                for (int i = 0; i < s.frames; i++)
                    arr[i] = Sprite.Create(tex, new Rect(i * fw, 0, fw, tex.height), pivot, ppu, 0, SpriteMeshType.FullRect);
                d[s.clip] = arr;
            }
            return d.ContainsKey("idle") ? d : null;
        }

        /// <summary>Slice rows of a grid sheet (row 0 = top) into clips.</summary>
        public static Dictionary<string, Sprite[]> LoadGrid(string path, int cols, int rows, (string clip, int row, int frames)[] defs,
                                                            float frameUnits, Vector2 pivot)
        {
            var tex = Resources.Load<Texture2D>("Sprites/Anim/" + path);
            if (tex == null) return null;
            Prep(tex);
            float cw = tex.width / (float)cols, ch = tex.height / (float)rows, ppu = ch / frameUnits;
            var d = new Dictionary<string, Sprite[]>();
            foreach (var c in defs)
            {
                var arr = new Sprite[c.frames];
                float y = tex.height - (c.row + 1) * ch;
                for (int i = 0; i < c.frames; i++)
                    arr[i] = Sprite.Create(tex, new Rect(i * cw, y, cw, ch), pivot, ppu, 0, SpriteMeshType.FullRect);
                d[c.clip] = arr;
            }
            return d;
        }

        static void Prep(Texture2D tex) { tex.filterMode = FilterMode.Point; tex.wrapMode = TextureWrapMode.Clamp; }
    }
}
