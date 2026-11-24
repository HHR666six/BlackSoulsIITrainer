namespace BlackSoulsTrainer;

internal sealed class LivePartyEditor(RgssRuntime ruby, LiveActorReader actors)
{
    internal const int MaxSouls = 99_999_999;
    internal const int MaxQuantity = 99;
    internal const int MinSen = -1_073_741_824, MaxSen = 1_073_741_823;
    private const int SenVariable = 38;
    private static readonly (int Id, int Threshold)[] SenSwitches = [(14, 0), (15, 30), (16, 70)];

    internal enum Kind { Item, Weapon, Armor }
    internal enum Category { Ordinary, SkillBook, Weapon, Equipment, KeyItem }
    internal readonly record struct ItemKey(Kind Kind, int Id);
    internal sealed record ItemStack(ItemKey Key, string Name, int Quantity);
    internal sealed record CatalogItem(ItemKey Key, string Name, Category Category, int Limit);

    private static readonly (Kind Kind, string Field, string Database)[] Containers =
    [
        (Kind.Item, "@items", "$data_items"),
        (Kind.Weapon, "@weapons", "$data_weapons"),
        (Kind.Armor, "@armors", "$data_armors")
    ];
    private readonly Dictionary<ItemKey, string> _names = new();
    private int _nameGeneration;
    private List<CatalogItem>? _catalog;

    internal List<CatalogItem>? ReadCatalog(LiveActorReader.Identity owner)
    {
        if (_nameGeneration != owner.Generation)
        {
            _names.Clear();
            _catalog = null;
            _nameGeneration = owner.Generation;
        }
        if (_catalog is not null) return _catalog;
        var catalog = new List<CatalogItem>();
        foreach (var (kind, _, database) in Containers)
        {
            if (ruby.Array(ruby.Global(database)) is not { } entries) return null;
            for (int id = 1; id < entries.Length; id++)
            {
                var key = new ItemKey(kind, id);
                if (ruby.IntegerField(entries[id], "@id") != id ||
                    ruby.String(ruby.Field(entries[id], "@name"))?.Trim() is not { Length: > 0 } name ||
                    (kind == Kind.Item && id == 193))
                    continue;
                var category = Classify(key, entries[id]);
                var limit = QuantityLimit(key, entries[id], category);
                catalog.Add(new CatalogItem(key, name, category, limit));
                _names[key] = name;
            }
        }
        return actors.ReadIdentity() == owner ? _catalog = catalog : null;
    }

    private Category Classify(ItemKey key, int item)
    {
        if (key.Kind == Kind.Weapon) return Category.Weapon;
        if (key.Kind == Kind.Armor) return Category.Equipment;
        if (ruby.IntegerField(item, "@itype_id") == 2) return Category.KeyItem;
        return ruby.Array(ruby.Field(item, "@effects"))?.Any(effect => ruby.IntegerField(effect, "@code") == 43) == true
            ? Category.SkillBook : Category.Ordinary;
    }

    private int QuantityLimit(ItemKey key, int item, Category category)
    {
        if (category == Category.KeyItem) return 1;
        // Flask charges are managed by events. Adding a missing flask is fine, but leave refills to the game.
        if (key.Kind == Kind.Item && key.Id is 1 or 2 or 47 or 71) return 1;
        if (ruby.String(ruby.Field(item, "@note"))?.Contains("<保存禁止>", StringComparison.Ordinal) == true)
            return 1;
        if (key.Kind == Kind.Item && ruby.Field(item, "@consumable") == RgssRuntime.False &&
            ruby.Array(ruby.Field(item, "@effects"))?.Any(effect => ruby.IntegerField(effect, "@code") == 44) == true)
            return 1;
        return MaxQuantity;
    }

    internal int? ReadSouls(LiveActorReader.Identity owner) => ruby.IntegerField(owner.Party, "@gold");

    internal int? ReadSen()
    {
        if (ruby.Global("$game_variables") is not int variables) return null;
        int? value = ruby.ArrayItem(ruby.Field(variables, "@data"), SenVariable, RgssRuntime.Nil);
        return value is RgssRuntime.Nil or RgssRuntime.False ? 0 : RgssRuntime.Fixnum(value);
    }

    internal bool WriteSen(LiveActorReader.Identity owner, int value)
    {
        if (value is < MinSen or > MaxSen || actors.ReadIdentity() != owner ||
            ruby.Global("$game_variables") is not int variables ||
            ruby.Global("$game_switches") is not int switches ||
            ruby.Global("$game_map") is not int map)
            return false;

        int? variableData = ruby.Field(variables, "@data"), switchData = ruby.Field(switches, "@data");
        if (ruby.WritableArrayItemAddress(variableData, SenVariable) is not long senAddress ||
            ruby.Word(senAddress) is not int oldSen ||
            (oldSen is not (RgssRuntime.Nil or RgssRuntime.False) && RgssRuntime.Fixnum(oldSen) is null) ||
            ruby.FieldAddress(map, "@need_refresh") is not long refreshAddress ||
            ruby.Word(refreshAddress) is not (RgssRuntime.False or RgssRuntime.True or RgssRuntime.Nil))
            return false;

        var writes = new List<(long Address, int Before, int After)>
        {
            (senAddress, oldSen, GameMemory.EncodeFixnum(value))
        };
        foreach (var (id, threshold) in SenSwitches)
        {
            if (ruby.WritableArrayItemAddress(switchData, id) is not long address ||
                ruby.Word(address) is not (int before and (RgssRuntime.False or RgssRuntime.True or RgssRuntime.Nil)))
                return false;
            writes.Add((address, before, value <= threshold ? RgssRuntime.True : RgssRuntime.False));
        }

        bool IsCurrent()
        {
            if (actors.ReadIdentity() != owner || ruby.Global("$game_variables") != variables ||
                ruby.Global("$game_switches") != switches || ruby.Global("$game_map") != map ||
                ruby.Field(variables, "@data") != variableData || ruby.Field(switches, "@data") != switchData ||
                ruby.WritableArrayItemAddress(variableData, SenVariable) != senAddress ||
                ruby.FieldAddress(map, "@need_refresh") != refreshAddress)
                return false;
            for (int i = 0; i < SenSwitches.Length; i++)
                if (ruby.WritableArrayItemAddress(switchData, SenSwitches[i].Id) != writes[i + 1].Address)
                    return false;
            return true;
        }

        if (!IsCurrent()) return false;
        int applied = 0;
        foreach (var (address, before, after) in writes)
        {
            if (!ruby.TryReplaceWord(address, before, after)) break;
            applied++;
        }
        if (applied == writes.Count &&
            ruby.Word(refreshAddress) is (int refresh and (RgssRuntime.False or RgssRuntime.True or RgssRuntime.Nil)) &&
            ruby.TryReplaceWord(refreshAddress, refresh, RgssRuntime.True))
            return true;

        // Restore only the slots this write changed and only while they still belong to this game.
        if (applied > 0 && IsCurrent())
        {
            for (int i = applied - 1; i >= 0; i--)
            {
                var (address, before, after) = writes[i];
                if (before != after) ruby.TryReplaceWord(address, after, before);
            }
        }
        return false;
    }

    internal List<ItemStack> ReadInventory(LiveActorReader.Identity owner)
    {
        if (_nameGeneration != owner.Generation)
        {
            _names.Clear();
            _catalog = null;
            _nameGeneration = owner.Generation;
        }
        var result = new List<ItemStack>();
        foreach (var (kind, field, database) in Containers)
        {
            foreach (var entry in ruby.HashEntries(ruby.Field(owner.Party, field)))
            {
                if (RgssRuntime.Fixnum(entry.Key) is not (> 0 and int id) ||
                    RgssRuntime.Fixnum(entry.Value) is not (> 0 and int amount))
                    continue;
                var key = new ItemKey(kind, id);
                if (!_names.TryGetValue(key, out string? name))
                {
                    int? item = ruby.ArrayItem(ruby.Global(database), id);
                    string? decoded = item is int obj && ruby.IntegerField(obj, "@id") == id
                        ? ruby.String(ruby.Field(obj, "@name")) : null;
                    if (!string.IsNullOrWhiteSpace(decoded)) _names[key] = decoded;
                    name = string.IsNullOrWhiteSpace(decoded) ? $"{KindName(kind)} #{id}" : decoded;
                }
                result.Add(new ItemStack(key, name, amount));
            }
        }
        return result.OrderBy(item => item.Key.Kind).ThenBy(item => item.Key.Id).ToList();
    }

    internal bool WriteSouls(LiveActorReader.Identity owner, int amount)
    {
        if (amount is < 0 or > MaxSouls || actors.ReadIdentity() != owner ||
            ruby.FieldAddress(owner.Party, "@gold") is not long address ||
            RgssRuntime.Fixnum(ruby.Word(address)) is not (>= 0 and int previous) ||
            actors.ReadIdentity() != owner || ruby.FieldAddress(owner.Party, "@gold") != address)
            return false;
        return ruby.TryReplaceFixnum(address, previous, amount);
    }

    internal bool WriteQuantity(LiveActorReader.Identity owner, ItemKey key, int amount)
    {
        if (amount is < 1 or > MaxQuantity || key.Id is < 1 or > 16384 ||
            (uint)key.Kind >= Containers.Length || actors.ReadIdentity() != owner)
            return false;

        var (_, field, database) = Containers[(int)key.Kind];
        if (ruby.ArrayItem(ruby.Global(database), key.Id) is int item && RgssRuntime.Pointer(item) &&
            amount > QuantityLimit(key, item, Classify(key, item)))
            return false;
        int? hash = ruby.Field(owner.Party, field);
        int encodedKey = GameMemory.EncodeFixnum(key.Id);
        foreach (var entry in ruby.HashEntries(hash))
        {
            if (entry.Key != encodedKey || RgssRuntime.Fixnum(entry.Value) is not (> 0 and int previous)) continue;
            if (actors.ReadIdentity() != owner || ruby.Field(owner.Party, field) != hash ||
                !ruby.HashEntries(hash).Any(current => current.Key == encodedKey &&
                    current.ValueAddress == entry.ValueAddress && current.Value == entry.Value))
                return false;
            return ruby.TryReplaceFixnum(entry.ValueAddress, previous, amount);
        }
        return false;
    }

    internal static string KindName(Kind kind) => kind switch
    {
        Kind.Weapon => "武器",
        Kind.Armor => "防具",
        _ => "道具"
    };

    internal static string CategoryName(Category category) => category switch
    {
        Category.SkillBook => "技能书",
        Category.Weapon => "武器",
        Category.Equipment => "装备",
        Category.KeyItem => "重要道具",
        _ => "普通道具"
    };
}
