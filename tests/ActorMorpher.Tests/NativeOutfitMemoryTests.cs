using System;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using ActorMorpher.Actors;
using ActorMorpher.Appearance;
using ActorMorpher.BulkOutfit;
using ActorMorpher.Diagnostics;
using ActorMorpher.Interop;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using Xunit;
using ObjectKind = Dalamud.Game.ClientState.Objects.Enums.ObjectKind;

namespace ActorMorpher.Tests;

public sealed unsafe class NativeOutfitMemoryTests
{
    [Theory]
    [InlineData(CharacterBase.ModelType.Human, true)]
    [InlineData(CharacterBase.ModelType.DemiHuman, false)]
    public void AttachedPasteUsesTheRenderedBodyEvenWhenTheBackingModelIsNotHuman(
        CharacterBase.ModelType renderedType, bool expected)
    {
        Character rider = default;
        Human rendered = default;
        CharacterBase parent = default;
        var draw = (CharacterBase*)&rendered;
        var table = stackalloc nint[72];
        new Span<nint>(table, 72).Clear();
        table[50] = (nint)(delegate* unmanaged<CharacterBase*, CharacterBase.ModelType>)&ReadTestModelType;
        table[69] = (nint)(delegate* unmanaged<CharacterBase*, uint, EquipmentModelId*, byte>)&QueueEquipment;
        *(nint**)&rendered = table;
        draw->TargetStatus = (int)renderedType;
        draw->Attach.ExecuteType = 3;
        draw->Attach.OwnerCharacter = &parent;
        var pending = stackalloc byte[10 * 32];
        new Span<byte>(pending, 10 * 32).Clear();
        rendered.ChangedEquipData = pending;
        rider.DrawObject = (DrawObject*)draw;
        rider.ObjectKind = FFXIVClientStructs.FFXIV.Client.Game.Object.ObjectKind.EventNpc;
        rider.ModelContainer.ModelCharaId = 99;

        var address = (nint)(&rider);
        var obj = PasteStub.Create<IGameObject>(name => name switch
        {
            "get_Address" => address,
            "get_GameObjectId" => 123ul,
            "get_EntityId" => 456u,
            _ => throw new InvalidOperationException(name),
        });
        var target = new ActorSnapshot(new(200, 123, 456, 1, ObjectKind.EventNpc, 30),
            new(200, 123, 456, false, 30), "Rider", ObjectKind.EventNpc, 1, 0, 1, 0, 1, 0, 1, false);
        var memory = new NativeOutfitMemory(PasteStub.Create<IObjectTable>(_ => obj),
            PasteStub.Create<IHumanModelClassifier>(_ => false), NullDiagnosticLog.Instance,
            PasteStub.Create<ISigScanner>(_ => nint.Zero));
        var body = new ArmorAppearance(51, 2, 7, 8);
        var outfit = OutfitData.Create(Enumerable.Range(0, 10).Select(slot => slot == 1 ? body : default),
            FacewearAppearance.Unavailable, true, false);

        Assert.Equal(expected, memory.TryPasteAttachedEquipment(target, EquipmentCopyData.FromOutfit(outfit)));
        Assert.Equal(expected ? Model(body).Value : 0UL, *(ulong*)(pending + 32));
        Assert.Equal((nint)draw, (nint)rider.DrawObject);
        Assert.Equal((nint)(&parent), (nint)draw->Attach.OwnerCharacter);
        Assert.Equal(99, rider.ModelContainer.ModelCharaId);
    }

    [UnmanagedCallersOnly]
    private static CharacterBase.ModelType ReadTestModelType(CharacterBase* draw)
        => (CharacterBase.ModelType)draw->TargetStatus;

    public class PasteStub : DispatchProxy
    {
        private Func<string, object?> member = null!;

        public static T Create<T>(Func<string, object?> member) where T : class
        {
            var stub = Create<T, PasteStub>();
            ((PasteStub)(object)stub).member = member;
            return stub;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => member(targetMethod!.Name);
    }

    [Fact]
    public void WeaponPasteDoesNotClearColorsBeforeMaterialBuffersExist()
    {
        Weapon weapon = default;
        ((CharacterBase*)(&weapon))->SlotCount = 1;

        Assert.False(NativeOutfitMemory.ApplyWeaponColors(&weapon, 0, default, clear: true).Applied);
    }

    [Fact]
    public void HiddenHeadKeepsEquipmentAndDyesThroughCaptureEditAndShow()
    {
        Character character = default;
        Human human = default;
        var table = stackalloc nint[72];
        new Span<nint>(table, 72).Clear();
        table[69] = (nint)(delegate* unmanaged<CharacterBase*, uint, EquipmentModelId*, byte>)&QueueEquipment;
        *(nint**)&human = table;
        var pending = stackalloc byte[10 * 32];
        new Span<byte>(pending, 10 * 32).Clear();
        human.ChangedEquipData = pending;
        character.DrawData.EquipmentModelIds[0] = new EquipmentModelId { Id = 123, Variant = 4, Stain0 = 5, Stain1 = 6 };
        human.EquipmentModels[0] = character.DrawData.EquipmentModelIds[0];
        human.EquipmentModels[1] = new EquipmentModelId { Id = 789, Variant = 3 };
        var original = NativeOutfitMemory.CaptureEquipped(&character, &human);
        var head = new ArmorAppearance(456, 2, 7, 8) { Color1 = new DyeColor(.1f, .2f, .3f),
            Color2 = new DyeColor(.7f, .8f, .9f) };
        var selected = original with { Equipment = original.Equipment.SetItem(0, head) };
        var hidden = HeadgearSettings.Change(selected, HeadgearSetting.Visible, false);
        character.DrawData.IsHatHidden = true;
        NativeOutfitMemory.ApplyRenderedEquipment(&human, hidden, true);
        Assert.Equal(0ul, *(ulong*)pending);
        // TEST_ONLY consumption of native queue: the game keeps a zero draw slot while hidden.
        human.EquipmentModels[0] = default;
        var captured = NativeOutfitMemory.CaptureEquipped(&character, &human, retained: hidden);
        Assert.Equal(head, captured.Equipment[0]);
        Assert.Equal(selected.Equipment[1], captured.Equipment[1]);
        Assert.True(OutfitDataValueComparer.AreEqual(hidden, captured)); // pin does not see an unequip
        Assert.Equal((ushort)0, NativeOutfitMemory.CaptureRendered(&character, &human).Equipment[0].Set);
        var unmanaged = NativeOutfitMemory.CaptureEquipped(&character, &human);
        Assert.Equal(original.Equipment[0], unmanaged.Equipment[0]);
        var shown = HeadgearSettings.Change(captured, HeadgearSetting.Visible, true);
        *(ulong*)pending = character.DrawData.EquipmentModelIds[0].Value; // native Show queues backing
        character.DrawData.IsHatHidden = false;
        NativeOutfitMemory.ApplyRenderedEquipment(&human, shown, true);
        Assert.Equal(Model(head).Value, *(ulong*)pending);
        var waiting = NativeOutfitMemory.CaptureEquipped(&character, &human, retained: shown);
        Assert.Equal(head, waiting.Equipment[0]);
        var editedBody = EquipmentChoice.Replace(waiting, new EquipmentChoiceKey(1, 999, 1));
        NativeOutfitMemory.ApplyRenderedEquipment(&human, editedBody);
        Assert.Equal(Model(head).Value, *(ulong*)pending);
        Assert.Equal(head, editedBody.Equipment[0]);
        // A different native head request must not be mistaken for our retained selection.
        *(ulong*)pending = character.DrawData.EquipmentModelIds[0].Value;
        Assert.Equal((ushort)0, NativeOutfitMemory.CaptureEquipped(&character, &human,
            retained: shown).Equipment[0].Set);
        human.EquipmentModels[0] = Model(head);
        human.SlotNeedsUpdateBitfield &= ~1u;
        var visible = NativeOutfitMemory.WithColors(NativeOutfitMemory.CaptureEquipped(&character, &human), shown);
        Assert.Equal(head, visible.Equipment[0]);
        Assert.Equal((ushort)123, character.DrawData.EquipmentModelIds[0].Id);
    }

    [Fact]
    public void UnequippingWhileHiddenStaysEmptyWhenNativeShowQueuesBacking()
    {
        Character character = default;
        Human human = default;
        var table = stackalloc nint[72];
        new Span<nint>(table, 72).Clear();
        table[69] = (nint)(delegate* unmanaged<CharacterBase*, uint, EquipmentModelId*, byte>)&QueueEquipment;
        *(nint**)&human = table;
        var pending = stackalloc byte[10 * 32];
        new Span<byte>(pending, 10 * 32).Clear();
        human.ChangedEquipData = pending;
        character.DrawData.EquipmentModelIds[0] = new EquipmentModelId { Id = 123, Variant = 4 };
        character.DrawData.IsHatHidden = true;
        var hidden = NativeOutfitMemory.CaptureEquipped(&character, &human);
        var removed = EquipmentChoice.Replace(hidden, new EquipmentChoiceKey(0, 0, 0));
        var captured = NativeOutfitMemory.CaptureEquipped(&character, &human, retained: removed);
        Assert.Equal((ushort)0, captured.Equipment[0].Set);
        var shown = HeadgearSettings.Change(captured, HeadgearSetting.Visible, true);
        character.DrawData.IsHatHidden = false;
        *(ulong*)pending = character.DrawData.EquipmentModelIds[0].Value;
        NativeOutfitMemory.ApplyRenderedEquipment(&human, shown, true);
        Assert.Equal(0ul, *(ulong*)pending);
        Assert.Equal(1, *(int*)(pending + 8));
        Assert.Equal((ushort)0, NativeOutfitMemory.CaptureEquipped(&character, &human,
            retained: shown).Equipment[0].Set);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EarToggleUsesTheGameRenderFlagsAndPreservesOtherFlags(bool hidden)
    {
        CharacterBase model = default;
        model.VisorToggled = true;
        model.HideVieraEars = !hidden;
        var original = model.StateFlags;
        NativeOutfitMemory.ApplyEarVisibility(&model, null);
        Assert.Equal(original, model.StateFlags);
        NativeOutfitMemory.ApplyEarVisibility(&model, hidden);
        Assert.Equal(hidden, model.HideVieraEars);
        Assert.True(model.VieraEarsChanging);
        Assert.True(model.VisorToggled);
        model.VieraEarsChanging = false;
        NativeOutfitMemory.ApplyEarVisibility(&model, hidden);
        Assert.False(model.VieraEarsChanging);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EarCaptureUsesTheRenderedStateInsteadOfRestoredBacking(bool hidden)
    {
        Character character = default;
        Human human = default;
        character.DrawData.VieraEarsHidden = !hidden;
        ((CharacterBase*)&human)->HideVieraEars = hidden;
        var captured = NativeOutfitMemory.CaptureRendered(&character, &human);
        Assert.Equal(hidden, captured.VieraEarsHidden);
        Assert.Equal(!hidden, character.DrawData.VieraEarsHidden);
    }

    [Theory]
    [InlineData(900, 3, true, 17)]
    [InlineData(900, 4, true, 18)]
    [InlineData(0, 0, true, 0)]
    [InlineData(901, 3, false, 0)]
    [InlineData(900, 5, false, 0)]
    public void RenderedFacewearResolvesModelAndVariantToSheetRow(
        ushort model, byte variant, bool available, ushort rowId)
    {
        // TEST_ONLY native buffers. Backing row deliberately differs from rendered appearance.
        Character character = default;
        Human human = default;
        character.DrawData.GlassesIds[0] = 23;
        human.Glasses0 = new EquipmentModelId { Id = model, Variant = variant };
        var lookup = new FacewearModelLookup(new (ushort, ushort, byte)[] { (17, 900, 3), (18, 900, 4) });
        var outfit = NativeOutfitMemory.CaptureRendered(&character, &human, lookup.Resolve);
        Assert.Equal(new FacewearAppearance(available, rowId), outfit.Facewear);
        Assert.Equal((ushort)23, character.DrawData.GlassesIds[0]);
        Assert.Equal(model, human.Glasses0.Id);
        Assert.Equal(variant, human.Glasses0.Variant);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ArmorApplyAndRestoreQueueRenderedSlotsWithoutChangingBacking(bool nativeReturnsFalse)
    {
        Character character = default;
        Human human = default;
        var table = stackalloc nint[72];
        new Span<nint>(table, 72).Clear();
        table[69] = (nint)(delegate* unmanaged<CharacterBase*, uint, EquipmentModelId*, byte>)&QueueEquipment;
        *(nint**)&human = table;
        // TEST_ONLY queue: value, call count, return flag. No FF14 functions execute.
        var pending = stackalloc byte[10 * 32];
        new Span<byte>(pending, 10 * 32).Clear();
        human.ChangedEquipData = pending;
        var original = OutfitData.Create(Enumerable.Range(0, 10)
            .Select(i => new ArmorAppearance((ushort)(9160 + i), 1, 0, 0)),
            new FacewearAppearance(true, 0), true, false);
        for (var i = 0; i < 10; ++i)
        {
            var armor = original.Equipment[i];
            character.DrawData.EquipmentModelIds[i] = Model(armor);
            human.EquipmentModels[i] = Model(armor);
            pending[i * 32 + 16] = nativeReturnsFalse ? (byte)1 : (byte)0;
        }
        var backing = character.DrawData.EquipmentModelIds.ToArray();
        var desired = OutfitData.Create(Enumerable.Range(0, 10)
            .Select(i => i % 2 == 0 ? default : new ArmorAppearance(51, 2, (byte)i, 7)),
            new FacewearAppearance(true, 0), true, false);
        var second = desired with { Equipment = original.Equipment };

        foreach (var outfit in new[] { desired, second, desired, original })
        {
            var before = human.EquipmentModels.ToArray();
            NativeOutfitMemory.ApplyRenderedEquipment(&human, outfit);
            Assert.Equal(backing, character.DrawData.EquipmentModelIds.ToArray());
            for (var i = 0; i < 10; ++i)
            {
                var model = Model(outfit.Equipment[i]);
                var expectedCalls = before[i].Value == model.Value ? 0 : 1;
                Assert.Equal(expectedCalls, *(int*)(pending + i * 32 + 8));
                if (expectedCalls != 0)
                    Assert.Equal(model.Value, *(ulong*)(pending + i * 32));
                // TEST_ONLY consume the queue; runtime loading remains separately unverified.
                human.EquipmentModels[i] = model;
                *(int*)(pending + i * 32 + 8) = 0;
            }
        }
        NativeOutfitMemory.ApplyRenderedEquipment(&human, original);
        for (var i = 0; i < 10; ++i)
            Assert.Equal(0, *(int*)(pending + i * 32 + 8));
        Assert.Equal(backing, character.DrawData.EquipmentModelIds.ToArray());
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 7)]
    [InlineData(true, 7)]
    public void HeadSelectionKeepsRequestedPendingValueAfterSetterSubstitution(bool nativeReturnsFalse, byte stain)
    {
        // TEST_ONLY native buffers and setter; no FF14 execution.
        Character character = default;
        Human human = default;
        var table = stackalloc nint[72];
        new Span<nint>(table, 72).Clear();
        table[69] = (nint)(delegate* unmanaged<CharacterBase*, uint, EquipmentModelId*, byte>)&SubstituteHead;
        *(nint**)&human = table;
        var pending = stackalloc byte[10 * 32];
        new Span<byte>(pending, 10 * 32).Clear();
        human.ChangedEquipData = pending;
        pending[16] = nativeReturnsFalse ? (byte)1 : (byte)0;
        human.SlotNeedsUpdateBitfield = 1u << 4;
        var original = OutfitData.Create(Enumerable.Range(0, 10)
            .Select(i => new ArmorAppearance((ushort)(891 + i), 1, stain, stain)),
            new FacewearAppearance(true, 17), true, false);
        for (var i = 0; i < 10; ++i)
        {
            character.DrawData.EquipmentModelIds[i] = Model(original.Equipment[i]);
            human.EquipmentModels[i] = Model(original.Equipment[i]);
            *(ulong*)(pending + i * 32) = Model(original.Equipment[i]).Value;
        }
        var backing = character.DrawData.EquipmentModelIds.ToArray();
        foreach (var head in new[] { new EquipmentChoiceKey(0, 0, 0), new(0, 6023, 1), new(0, 891, 1) })
        {
            var desired = EquipmentChoice.Replace(original, head);
            NativeOutfitMemory.ApplyRenderedEquipment(&human, desired);
            Assert.Equal(Model(desired.Equipment[0]).Value, *(ulong*)pending);
            Assert.Equal(1, *(int*)(pending + 8));
            Assert.Equal((1u << 4) | 1u, human.SlotNeedsUpdateBitfield);
            Assert.Equal(backing, character.DrawData.EquipmentModelIds.ToArray());
            for (var i = 1; i < 10; ++i)
            {
                Assert.Equal(Model(original.Equipment[i]).Value, *(ulong*)(pending + i * 32));
                Assert.Equal(0, *(int*)(pending + i * 32 + 8));
            }
            human.EquipmentModels[0] = Model(desired.Equipment[0]);
            *(int*)(pending + 8) = 0;
            human.SlotNeedsUpdateBitfield = 1u << 4;
            NativeOutfitMemory.ApplyRenderedEquipment(&human, desired);
            Assert.Equal(0, *(int*)(pending + 8));
            Assert.Equal(1u << 4, human.SlotNeedsUpdateBitfield);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyIndividualPlayerRestoreKeepsArmorAfterSubstitutionOrStalePending(bool restore)
    {
        Human human = default;
        var table = stackalloc nint[72];
        new Span<nint>(table, 72).Clear();
        table[69] = (nint)(delegate* unmanaged<CharacterBase*, uint, EquipmentModelId*, byte>)&SubstituteHead;
        *(nint**)&human = table;
        var pending = stackalloc byte[10 * 32];
        new Span<byte>(pending, 10 * 32).Clear();
        human.ChangedEquipData = pending;
        var original = OutfitData.Create(Enumerable.Range(0, 10)
            .Select(i => i == 3 ? default : new ArmorAppearance((ushort)(100 + i), 2, 7, 33)),
            FacewearAppearance.Unavailable, false, false);
        human.EquipmentModels[2] = Model(original.Equipment[2]);
        human.SlotNeedsUpdateBitfield = (1u << 2) | (1u << 3);
        *(ulong*)(pending + 2 * 32) = 91;
        *(ulong*)(pending + 3 * 32) = 92;
        NativeOutfitMemory.ApplyRenderedEquipment(&human, original, restoreEquipment: restore);
        Assert.Equal(0UL, *(ulong*)pending);
        for (var slot = 1; slot < 10; slot++)
        {
            var stale = slot is 2 or 3;
            var entry = pending + slot * 32;
            Assert.Equal(restore ? Model(original.Equipment[slot]).Value
                : stale ? (ulong)(89 + slot) : 0xFFFFUL, *(ulong*)entry);
            Assert.Equal(!restore && stale ? 0 : 1, *(int*)(entry + 8));
        }
        Assert.Equal(restore ? 0x3feu : 0xcu, human.SlotNeedsUpdateBitfield);
    }

    [Fact]
    public void RestoringAlreadyLoadedHeadReplacesAStalePendingHead()
    {
        Human human = default;
        var table = stackalloc nint[72];
        new Span<nint>(table, 72).Clear();
        table[69] = (nint)(delegate* unmanaged<CharacterBase*, uint, EquipmentModelId*, byte>)&QueueEquipment;
        *(nint**)&human = table;
        var pending = stackalloc byte[10 * 32];
        new Span<byte>(pending, 10 * 32).Clear();
        human.ChangedEquipData = pending;
        human.SlotNeedsUpdateBitfield = 1u;
        *(ulong*)pending = 456;
        var original = OutfitData.Create(Enumerable.Repeat(default(ArmorAppearance), 10),
            new FacewearAppearance(true, 0), false, false);

        NativeOutfitMemory.ApplyRenderedEquipment(&human, original);

        Assert.Equal(0UL, *(ulong*)pending);
        Assert.Equal(1, *(int*)(pending + 8));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0x040384)]
    public void RestoringFacewearTargetsTheRenderedSlotEvenWhenGameOwnedSettingsAreAlreadySet(uint packed)
    {
        Human human = default;
        var table = stackalloc nint[73];
        new Span<nint>(table, 73).Clear();
        table[70] = (nint)(delegate* unmanaged<CharacterBase*, uint, EquipmentModelId*, byte>)&QueueGlasses;
        table[72] = (nint)(delegate* unmanaged<CharacterBase*, EquipmentModelId*, uint, void>)&GetSelectedGlasses;
        *(nint**)&human = table;
        human.Glasses0 = new EquipmentModelId { Id = 800, Variant = 3 };
        human.Glasses1 = new EquipmentModelId { Id = 801, Variant = 3 };

        NativeOutfitMemory.ApplyRenderedFacewear((CharacterBase*)&human, packed);

        Assert.Equal((ushort)packed, human.Glasses0.Id);
        Assert.Equal((byte)(packed >> 16), human.Glasses0.Variant);
        Assert.Equal((ushort)801, human.Glasses1.Id);
    }

    [UnmanagedCallersOnly]
    private static byte QueueGlasses(CharacterBase* draw, uint slot, EquipmentModelId* model)
    {
        if (slot == 0)
            ((Human*)draw)->Glasses0 = *model;
        return 1;
    }

    [UnmanagedCallersOnly]
    private static void GetSelectedGlasses(CharacterBase* draw, EquipmentModelId* model, uint slot)
        => *model = slot == 0 ? ((Human*)draw)->Glasses0 : default;

    [UnmanagedCallersOnly]
    private static byte SubstituteHead(CharacterBase* draw, uint slot, EquipmentModelId* model)
    {
        var entry = ((Human*)draw)->ChangedEquipData + slot * 32;
        model->Value = 0xFFFF;
        *(ulong*)entry = model->Value;
        ++*(int*)(entry + 8);
        return entry[16] != 0 ? (byte)0 : (byte)1;
    }

    private static EquipmentModelId Model(ArmorAppearance armor)
        => new() { Id = armor.Set, Variant = armor.Variant, Stain0 = armor.Stain1, Stain1 = armor.Stain2 };

    [UnmanagedCallersOnly]
    private static byte QueueEquipment(CharacterBase* draw, uint slot, EquipmentModelId* model)
    {
        var entry = ((Human*)draw)->ChangedEquipData + slot * 32;
        *(ulong*)entry = model->Value;
        ++*(int*)(entry + 8);
        return entry[16] != 0 ? (byte)0 : (byte)1;
    }
}
