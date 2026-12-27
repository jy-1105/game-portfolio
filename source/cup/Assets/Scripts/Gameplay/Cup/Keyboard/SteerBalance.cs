using System;
using Arrows = CupArrowKeys;

namespace Kobosanai.Keyboard
{
    /// <summary>
    /// 二つの矢印キーを押し替えながら、動き続けるカップを水平の近くに保つ操作。左右は ← →、前後は ↑ ↓ を使う。
    /// 角度は左と奥が正。制限時間、減水、成否の通知は CupCorrectionJudge が担当する。
    /// </summary>
    public sealed class SteerBalance
    {
        // 長いフレームを分割し、速さの境目と判定時間がフレームレートで変わらないようにする。
        private const float MaxStep = 1f / 480f;
        // 台車などの外力が釣り合っても、同じ向きに押すだけでは目標の時間に届かないようにする。
        private const float OneWayShare = 0.9f;

        private SteerBalanceSettings settings;
        // 正の向き（左・奥）と負の向き（右・手前）へ動かすキー。
        private Arrows plus = Arrows.Left, minus = Arrows.Right;
        private Arrows held, ignored, acting, scoredWay;
        private float driftDirection, balancedTime, awayTime, oneWayTime;
        private bool moved;

        private Arrows Pair => plus | minus;

        /// <summary>前後の課題か。false なら左右。</summary>
        public bool Vertical => plus == Arrows.Up;
        public bool Active { get; private set; }
        public bool Complete { get; private set; }
        /// <summary>チャレンジの傾きが付き終わり、キーで動かせるようになったか。</summary>
        public bool Ready { get; private set; }
        public float Angle { get; private set; }
        public float Velocity { get; private set; }
        public bool InRange { get; private set; }
        public float Progress => Active ? Math.Min(1f, balancedTime / settings.balanceSeconds) : 0f;

        /// <summary>いまカップを動かしているキー。両方押したときは後から押した方。</summary>
        public Arrows Acting => acting;

        public void Begin(SteerBalanceSettings values, Arrows pressed, bool vertical = false)
        {
            Reset();
            plus = vertical ? Arrows.Up : Arrows.Left;
            minus = vertical ? Arrows.Down : Arrows.Right;
            settings = values;
            Active = true;
            IgnoreHeldKeys(pressed);
        }

        public void Reset()
        {
            Active = Complete = InRange = Ready = moved = false;
            held = ignored = acting = scoredWay = Arrows.None;
            Angle = Velocity = driftDirection = balancedTime = awayTime = oneWayTime = 0f;
        }

        /// <summary>開始前や停止中から押しているキーを、一度離すまで使わない。別のキーはすぐに使える。</summary>
        public void IgnoreHeldKeys(Arrows pressed)
        {
            ignored = pressed & Pair;
            held = acting = Arrows.None;
        }

        /// <param name="gameAngle">チャレンジが加えた傾き。傾き終えるまではこの角度をそのまま使う。</param>
        /// <param name="tilted">チャレンジが傾け終えたか。</param>
        /// <param name="stageAngle">ステージが同じ軸に加えた傾き。判定だけに含める。</param>
        /// <param name="freezeJudge">方向転換の猶予中など、保った時間を増減させないか。</param>
        public void Tick(Arrows pressed, float dt, float gameAngle, bool tilted,
            float stageAngle, bool freezeJudge)
        {
            if (!Active || Complete || dt <= 0f) return;
            ReadKeys(pressed);
            if (!Ready)
            {
                Angle = gameAngle;
                driftDirection = Math.Sign(gameAngle);
                Ready = tilted;
                return;
            }

            int steps = Math.Max(1, (int)Math.Ceiling(dt / MaxStep - 0.001f));
            float step = dt / steps;
            for (int i = 0; i < steps && !Complete; i++)
            {
                Move(step);
                Judge(step, stageAngle, freezeJudge);
            }
        }

        // 押したままのキーがあっても、後から押したキーを優先する。
        private void ReadKeys(Arrows pressed)
        {
            pressed &= Pair;
            ignored &= pressed;
            Arrows now = pressed & ~ignored, added = now & ~held;
            if (now != Pair) acting = now;
            else if (added == Pair) acting = Arrows.None;   // 同じフレームに両方押し、順番が分からない
            else if (added != Arrows.None) acting = added;
            held = now;
        }

        private void Move(float dt)
        {
            float direction = acting == Arrows.None ? 0f : acting == plus ? 1f : -1f;
            float target, response;
            if (direction != 0f)
            {
                target = direction * (Math.Abs(Angle) > settings.innerAngle ? settings.outerSpeed : settings.innerSpeed);
                response = settings.inputResponse;
            }
            else
            {
                target = driftDirection * settings.driftSpeed;
                response = settings.driftResponse;
            }

            Velocity += (target - Velocity) * (1f - (float)Math.Exp(-dt / response));
            float before = Angle;
            Angle += Velocity * dt;
            if (Velocity != 0f) driftDirection = Math.Sign(Velocity);
            if (Math.Abs(Angle) >= settings.maxAngle)
            {
                Angle = Math.Sign(Angle) * settings.maxAngle;
                if (Velocity * Angle > 0f) Velocity = 0f;
            }
            if (direction != 0f && Velocity * direction > 0f && before * direction < 0f) moved = true;
        }

        // いまのキーで直せない、もう一方の軸の傾きは判定に含めない。
        private void Judge(float dt, float stageAngle, bool freeze)
        {
            InRange = Math.Abs(Angle + stageAngle) <= settings.balanceAngle;
            if (freeze) return;
            if (moved && InRange && acting != Arrows.None)
            {
                awayTime = 0f;
                if (acting != scoredWay)
                {
                    scoredWay = acting;
                    oneWayTime = 0f;
                }
                if (oneWayTime >= settings.balanceSeconds * OneWayShare) return;
                oneWayTime += dt;
                balancedTime += dt;
                Complete = balancedTime >= settings.balanceSeconds;
                return;
            }
            float graceLeft = Math.Max(0f, settings.graceSeconds - awayTime);
            awayTime += dt;
            balancedTime = Math.Max(0f, balancedTime - Math.Max(0f, dt - graceLeft) * settings.decayPerSecond);
        }
    }

    /// <summary>
    /// 傾く向きを選ぶ。最初の4回は左右と前後を交互に、すべての向きを一度ずつ出す。
    /// その後も4回ごとに全方向を一度ずつ出し、同じ向きは続けない。
    /// </summary>
    public sealed class LeanDeck
    {
        // 左、右、奥、手前。
        private static readonly (int pitch, int roll)[] Leans = { (0, 1), (0, -1), (1, 0), (-1, 0) };
        private readonly Random random;
        private readonly int[] order = new int[4];
        private int next = 4, last = -1;

        public LeanDeck(int seed) => random = new Random(seed);

        /// <summary>pitch は奥が 1・手前が -1、roll は左が 1・右が -1。</summary>
        public (int pitch, int roll) Next()
        {
            if (next == order.Length) Refill();
            last = order[next++];
            return Leans[last];
        }

        private void Refill()
        {
            next = 0;
            if (last < 0)
            {
                int side = random.Next(2), depth = random.Next(2);
                order[0] = side;
                order[1] = 2 + depth;
                order[2] = 1 - side;
                order[3] = 3 - depth;
                return;
            }
            for (int i = 0; i < order.Length; i++) order[i] = i;
            for (int i = order.Length - 1; i > 0; i--) Swap(i, random.Next(i + 1));
            if (order[0] == last) Swap(0, 1 + random.Next(order.Length - 1));
        }

        private void Swap(int a, int b) => (order[a], order[b]) = (order[b], order[a]);
    }
}
