namespace BlackSoulsTrainer;

internal static class ActorStats
{
    public const int Mhp = 0, Mmp = 1, Atk = 2, Def = 3, Mat = 4, Mdf = 5, Agi = 6, Luk = 7;
    internal const int ParameterRate = 21, ExtraParameter = 22, SpecialParameter = 23;
    internal static readonly (string Name, int Code, int Index)[] CombatRates =
    [
        ("命中率", ExtraParameter, 0),
        ("回避率", ExtraParameter, 1),
        ("暴击率", ExtraParameter, 2),
        ("魔法回避率", ExtraParameter, 4),
        ("反击率", ExtraParameter, 6),
        ("HP再生率", ExtraParameter, 7),
        ("MP再生率", ExtraParameter, 8),
        ("防御效果", SpecialParameter, 1),
        ("MP消费", SpecialParameter, 4)
    ];

    internal readonly record struct Parameter(double Base, int Bonus, int EquipBonus, double Rate,
        int Minimum, int Maximum, int Adjustment = 0)
    {
        internal int Value => Evaluate(Bonus);

        private int Evaluate(int bonus)
            => (int)Math.Max(Minimum, Math.Min(Maximum, (Base + ((long)bonus + EquipBonus)) * Rate)) + Adjustment;

        internal (int Bonus, int Value) ClosestTo(int target)
        {
            int current = Value;
            if (target == current || Rate == 0) return (Bonus, current);

            int valueDirection = target > current ? 1 : -1;
            int step = Rate > 0 ? valueDirection : -valueDirection;
            int endpoint = step > 0 ? GameMemory.MaxFixnum : GameMemory.MinFixnum;
            int endValue = Evaluate(endpoint);
            int goal = Math.Clamp(target, Math.Min(current, endValue), Math.Max(current, endValue));
            if (goal == current) return (Bonus, current);

            long distance = FindFirst(goal, step, valueDirection, Math.Abs((long)endpoint - Bonus));
            int before = Evaluate(BonusAt(distance - 1, step));
            int after = Evaluate(BonusAt(distance, step));
            if (Math.Abs((long)before - goal) <= Math.Abs((long)after - goal))
                distance = FindFirst(before, step, valueDirection, distance - 1);
            int bonus = BonusAt(distance, step);
            return (bonus, Evaluate(bonus));
        }

        // Search from the existing bonus so reaching a cap uses the smallest possible change.
        private long FindFirst(int goal, int step, int valueDirection, long high)
        {
            long low = 0;
            while (low < high)
            {
                long mid = low + (high - low) / 2;
                if (valueDirection * ((long)Evaluate(BonusAt(mid, step)) - goal) >= 0)
                    high = mid;
                else
                    low = mid + 1;
            }
            return low;
        }

        private int BonusAt(long distance, int step) => (int)(Bonus + distance * step);
    }

    internal static Parameter CreateParameter(int index, int level, int currentBase, int previousBase, int bonus,
        int equipBonus, int overLevelRate, double rate, int buff, int limitIncrease)
    {
        int cap = index switch { Mhp => 999_999, Mmp => 99_999, _ => 9999 };
        int min = index == Mmp ? 0 : 1;
        double growth = level > 99
            ? Math.Truncate((currentBase - previousBase) * (level - 99.0) * 1.05 * (overLevelRate / 100.0))
            : 0;
        return new Parameter(currentBase + growth, bonus, equipBonus, rate * (1.0 + buff * 0.25),
            min, cap + limitIncrease);
    }

    internal static long? ExperienceForLevel(int level, int[] curve, long correction)
    {
        int basis = curve[0], extra = curve[1], acceleration = curve[2], divisor = curve[3];
        if (level < 1 || divisor <= 0) return null;
        double value = basis * Math.Pow(level - 1, 0.9 + acceleration / 250.0) * level * (level + 1.0)
            / (6 + (double)level * level / 50 / divisor) + (level - 1.0) * extra;
        value = Math.Round(value, MidpointRounding.AwayFromZero) + correction;
        return value is >= 0 and < long.MaxValue ? (long)value : null;
    }
}
