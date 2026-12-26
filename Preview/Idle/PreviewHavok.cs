using System.Buffers.Binary;
using System.Text;

namespace ActorMorpher.Preview;

// Older binary tagfiles carry their own class layouts. References use the order in which
// objects are saved, not the order of the skeletons, animations or bindings in the container.
internal ref struct PreviewHavok
{
    private readonly record struct Member(string Name, int Kind, string? Type);
    private readonly record struct Layout(string Name, Member[] Fields);
    internal sealed class Item(string name) : Dictionary<string, object>
    {
        internal readonly string Type = name;
        internal int Int(string key) => TryGetValue(key, out var val) ? (int)val : 0;
    }

    private ReadOnlyMemory<byte> remaining;
    private readonly List<string> strings = ["", ""];
    private readonly List<Layout> layouts = [new("", [])];
    private readonly List<Item> objects = [new("")];

    private ReadOnlyMemory<byte> Take(int count)
    {
        var data = remaining[..count];
        remaining = remaining[count..];
        return data;
    }

    // Sign in the low bit, six payload bits followed by seven per continuation byte.
    private int Number()
    {
        int v = Take(1).Span[0], negative = v & 1, result = (v >> 1) & 63;
        for (int shift = 6; (v & 128) != 0; shift += 7)
        {
            v = Take(1).Span[0];
            if (shift > 27 || shift == 27 && v > 15) throw new InvalidDataException();
            result |= (v & 127) << shift;
        }
        return negative != 0 ? -result : result;
    }

    private string Text()
    {
        int size = Number();
        if (size <= 0) return strings[-size];
        var result = Encoding.UTF8.GetString(Take(size).Span);
        strings.Add(result);
        return result;
    }

    internal PreviewHavok(ReadOnlyMemory<byte> data)
    {
        remaining = data;
        if (BinaryPrimitives.ReadUInt64LittleEndian(Take(8).Span) != 0xD011FACEcab00d1eUL
            || Number() != 1 || Number() != 3)
            throw new InvalidDataException("tagfile");
        // Inherited layouts are copied. Bound their combined size as well as each field list.
        int fieldBudget = data.Length;
        while (remaining.Span[0] == 4)
        {
            Number();
            var name = Text();
            Number(); // class version
            var inherited = layouts[Number()].Fields;
            int count = Number();
            if ((uint)count > remaining.Length / 2 || count > fieldBudget - inherited.Length)
                throw new InvalidDataException();
            var fields = new Member[checked(inherited.Length + count)];
            fieldBudget -= fields.Length;
            inherited.CopyTo(fields, 0);
            for (int i = inherited.Length; i < fields.Length; ++i)
            {
                var field = Text();
                int kind = Number();
                fields[i] = new(field, kind, (kind & 15) is 8 or 9 ? Text() : null);
            }
            layouts.Add(new(name, fields));
        }
    }

    private Item Read(Layout layout, int count, int depth = 0)
    {
        // Only mapper -> mapping -> simpleMappings needs two levels of inline structs.
        if (depth > 2) throw new InvalidDataException("nested struct");
        var value = new Item(layout.Name);
        var fields = layout.Fields;
        var mask = Take((fields.Length + 7) / 8).Span;
        for (int i = 0; i < fields.Length; i++)
        {
            if ((mask[i >> 3] & (1 << (i & 7))) == 0) continue;
            var (key, kind, type) = fields[i];
            bool array = (kind & 16) != 0;
            int n = array ? Number() : count;
            if ((uint)n > remaining.Length || array && count != 1 || (kind & 15) != 1 && n > ushort.MaxValue)
                throw new InvalidDataException(key);
            switch (kind & 15)
            {
                case 1:
                    value[key] = Take(n);
                    break;
                case 2:
                case 8:
                    bool column = layout.Name is "hkRootLevelContainerNamedVariant" or "hkaSkeletonMapperDataSimpleMapping";
                    if ((kind == 18 || kind == 2 && column) && n > 0 && Number() != 4)
                        throw new InvalidDataException(key);
                    if (!array && !column && count == 1)
                        value[key] = Number();
                    else
                    {
                        var ints = new int[n];
                        for (int j = 0; j < n; ++j) ints[j] = Number();
                        value[key] = ints;
                    }
                    break;
                case 3:
                    Take(checked(n * 4));
                    break;
                case 6:
                    value[key] = Take(checked(n * 48));
                    break;
                case 9:
                    if (n > 0 && type is "hkRootLevelContainerNamedVariant" or "hkaBone"
                        or "hkaSkeletonMapperData" or "hkaSkeletonMapperDataSimpleMapping")
                        value[key] = Read(layouts.Find(c => c.Name == type), n, depth + 1);
                    else if (n != 0)
                        throw new InvalidDataException(type);
                    break;
                case 10:
                    var text = new string[n];
                    for (int j = 0; j < n; ++j) text[j] = Text();
                    value[key] = text;
                    break;
                default: throw new InvalidDataException(key);
            }
        }
        return value;
    }

    private Item Get(int id, string expected)
    {
        while (objects.Count <= id)
        {
            if (Number() != 4) throw new InvalidDataException("object");
            objects.Add(Read(layouts[Number()], 1));
        }
        var obj = objects[id];
        return obj.Type == expected ? obj : throw new InvalidDataException(expected);
    }

    private Item Container()
    {
        var variants = (Item)Get(1, "hkRootLevelContainer")["namedVariants"];
        int index = Array.IndexOf((string[])variants["className"], "hkaAnimationContainer");
        return Get(((int[])variants["variant"])[index], "hkaAnimationContainer");
    }

    private int SkeletonId() => ((int[])Container()["skeletons"])[0];
    internal Item Skeleton() => Get(SkeletonId(), "hkaSkeleton");

    internal List<(Item Source, Item Pairs)> Mappers(int slot)
    {
        var result = new List<(Item, Item)>();
        int target = SkeletonId();
        var variants = (Item)Get(1, "hkRootLevelContainer")["namedVariants"];
        var classes = (string[])variants["className"];
        var names = (string[])variants["name"];
        var ids = (int[])variants["variant"];
        for (int i = 0; i < classes.Length; i++)
        {
            if (classes[i] != "hkaSkeletonMapper" || names[i] != slot.ToString()) continue;
            var mapping = (Item)Get(ids[i], "hkaSkeletonMapper")["mapping"];
            if (mapping.Int("skeletonB") != target || mapping.Int("mappingType") != 1)
                throw new InvalidDataException("mapper");
            result.Add((Get(mapping.Int("skeletonA"), "hkaSkeleton"), (Item)mapping["simpleMappings"]));
        }
        return result;
    }

    internal (Item Binding, Item Animation) Motion(int index)
    {
        var container = Container();
        var binding = Get(((int[])container["bindings"])[index], "hkaAnimationBinding");
        int id = binding.Int("animation");
        if (binding.Int("blendHint") != 0 || !((int[])container["animations"]).Contains(id))
            throw new InvalidDataException("binding");
        return (binding, Get(id, "hkaSplineCompressedAnimation"));
    }
}

