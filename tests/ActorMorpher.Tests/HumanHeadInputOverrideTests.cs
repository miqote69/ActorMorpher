using System;
using System.Linq;
using System.Runtime.InteropServices;
using ActorMorpher;
using ActorMorpher.Actors;
using ActorMorpher.Appearance;
using ActorMorpher.BulkOutfit;
using ActorMorpher.Interop;
using Dalamud.Game.ClientState.Objects.Enums;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Graphics.Scene;
using Xunit;

namespace ActorMorpher.Tests;

public sealed unsafe class HumanHeadInputOverrideTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CharacterResetUsesSelectedArmorDuringSetupWithoutChangingOrdinaryApply(bool reset)
    {
        using var f = new NativeInputs();
        var selected = Payload(456) with { IsPlayerCustomizeReset = reset };
        var before = f.DataBytes();
        var pending = f.PendingBytes();
        HumanHeadInputOverride.Invoke(selected, () => HumanHeadInputOverride.Dispatch(f.Human, f.Data, (_, data) =>
        {
            for (var slot = 0; slot < 10; ++slot)
                Assert.Equal(reset ? selected.Equipment[slot] : 0UL, ((Human.DrawData*)data)->Equipments[slot].Value);
            return 1;
        }));
        for (var slot = 0; slot < (reset ? 10 : 1); ++slot)
            BitConverter.GetBytes(selected.Equipment[slot]).CopyTo(pending, slot * 32);
        Assert.Equal(pending, f.PendingBytes());
        Assert.Equal(before, f.DataBytes());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ExplicitPlayerRestoreSuppliesFieldCustomizeAndArmorOnlyToFirstSetup(bool gpose, bool fail)
    {
        var player = new ActorSnapshot(new(0, 1, 1, 0, ObjectKind.Pc, 30),
            new((ushort)(gpose ? 201 : 0), gpose ? 2UL : 1UL, 1, gpose, 30),
            "Player", ObjectKind.Pc, 0, 0, 1, 1, 1, 1, 1, true);
        Assert.True(Plugin.UseFieldCustomizeForRestore(player, false));
        Assert.False(Plugin.UseFieldCustomizeForRestore(player, true));
        Assert.False(Plugin.UseFieldCustomizeForRestore(player with { IsLocalPlayer = false }, false));
        Assert.False(Plugin.UseFieldCustomizeForRestore(player with { ObjectKind = ObjectKind.EventNpc }, false));

        using var f = new NativeInputs();
        var field = Enumerable.Repeat((byte)11, 26).ToArray();
        Character source = default;
        source.DrawData.IsHatHidden = gpose;
        for (var slot = 0; slot < 10; slot++)
            source.DrawData.EquipmentModelIds[slot] = slot == 4 ? default : new EquipmentModelId
                { Id = (ushort)(900 + slot), Variant = 2, Stain0 = 7, Stain1 = 33 };
        var backing = source.DrawData.EquipmentModelIds.ToArray();
        var equipment = NativeRedrawBackend.RestoreEquipment(&source, null);
        for (var slot = 0; slot < 10; slot++)
            Assert.Equal(slot == 0 && gpose ? 0UL : backing[slot].Value, equipment[slot]);
        var replacement = Enumerable.Repeat((byte)72, 26).ToArray();
        new Span<byte>((void*)f.Data, sizeof(Human.DrawData)).Fill(0x6B);
        replacement.CopyTo(new Span<byte>((void*)f.Data, 26));
        var before = f.DataBytes();
        var pending = f.PendingBytes();
        f.Flags = 1u << 15;
        var failure = new InvalidOperationException("setup failed");
        var seen = 0;
        byte Setup(bool restore) => HumanHeadInputOverride.Dispatch(f.Human, f.Data, (_, data) =>
        {
            Assert.Equal(restore ? field : replacement, new ReadOnlySpan<byte>((void*)data, 26).ToArray());
            if (restore)
            {
                ++seen;
                Assert.Equal(equipment, ((Human.DrawData*)data)->Equipments.ToArray().Select(item => item.Value));
                if (fail) throw failure;
                // A setter in Setup has substituted every slot, including empty slots.
                for (var slot = 0; slot < 10; ++slot)
                    *(ulong*)(((Human*)f.Human)->ChangedEquipData + slot * 32) = 0xFFFF;
            }
            else Assert.Equal(before, f.DataBytes());
            return 1;
        });
        void Enable() => NativeDrawObjectInjector.InvokeLocalRestore(player, 0x1000, field, equipment, () =>
        {
            using var targetDraw = new NativeDrawObjectInjector.RestoreDrawScope(0x1000);
            NativeDrawObjectInjector.InvokeGameCreate(() =>
            {
                NativeDrawObjectInjector.InvokeGameCreate(() => Setup(false));
                Setup(true);
                return Setup(false);
            });
            NativeDrawObjectInjector.InvokeGameCreate(() => Setup(false));
        });
        if (fail) Assert.Same(failure, Assert.Throws<InvalidOperationException>(Enable));
        else Enable();
        NativeDrawObjectInjector.InvokeGameCreate(() => Setup(false));
        Assert.Equal(1, seen);
        Assert.Equal(before, f.DataBytes());
        Assert.Equal(backing, source.DrawData.EquipmentModelIds.ToArray());
        if (!fail)
            for (var slot = 0; slot < 10; ++slot)
                BitConverter.GetBytes(equipment[slot]).CopyTo(pending, slot * 32);
        Assert.Equal(pending, f.PendingBytes());
        Assert.Equal((1u << 15) | (fail ? 0u : 0x3ffu), f.Flags);
    }

    [Fact]
    public void MissingPendingBufferStillRunsSetupAndRestoresItsInput()
    {
        using var f = new NativeInputs();
        ((Human*)f.Human)->ChangedEquipData = null;
        var before = f.DataBytes();
        var request = Payload(456);
        Assert.Equal((nint)7, HumanHeadInputOverride.Invoke(request, () =>
            HumanHeadInputOverride.Dispatch(f.Human, f.Data, (_, data) =>
            {
                Assert.Equal(456UL, ((Human.DrawData*)data)->Equipments[0].Value);
                return 7;
            }), restoreEquipment: true));
        Assert.Equal(before, f.DataBytes());
        Assert.Equal(0xA0u, f.Flags);
    }

    [Fact]
    public void ExplicitRestoreKeepsPreviouslyRestoredBulkOriginalOverFieldArmor()
    {
        Character source = default;
        source.DrawData.IsHatHidden = true;
        var original = OutfitData.Create(Enumerable.Repeat(new ArmorAppearance(41, 3, 7, 8), 10),
            FacewearAppearance.Unavailable, true, false);
        Assert.Equal(original.Equipment.Select(ActorRegistry.ToEquipmentModelValue),
            NativeRedrawBackend.RestoreEquipment(&source, original));
        Assert.Equal(0UL, NativeRedrawBackend.RestoreEquipment(&source, original with { HatVisible = false })[0]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EarlierUnrelatedDrawCannotConsumeLocalRestoreEvenOnException(bool fail)
    {
        using var f = new NativeInputs();
        var player = new ActorSnapshot(new(0, 1, 1, 0, ObjectKind.Pc, 30), new(0, 1, 1, false, 30),
            "Player", ObjectKind.Pc, 0, 0, 1, 1, 1, 1, 1, true);
        var field = Enumerable.Repeat((byte)11, 26).ToArray();
        var before = f.DataBytes();
        var error = new InvalidOperationException("other actor");
        void OtherDraw()
        {
            using var other = new NativeDrawObjectInjector.RestoreDrawScope(0x2000);
            NativeDrawObjectInjector.InvokeGameCreate(() => HumanHeadInputOverride.Dispatch(f.Human, f.Data, (_, _) =>
            {
                Assert.Equal(before, f.DataBytes());
                if (fail) throw error;
                return 1;
            }));
        }
        NativeDrawObjectInjector.InvokeLocalRestore(player, 0x1000, field, Enumerable.Repeat(101UL, 10).ToArray(), () =>
        {
            using var target = new NativeDrawObjectInjector.RestoreDrawScope(0x1000);
            if (fail) Assert.Same(error, Assert.Throws<InvalidOperationException>(OtherDraw));
            else OtherDraw();
            NativeDrawObjectInjector.InvokeGameCreate(() => HumanHeadInputOverride.Dispatch(f.Human, f.Data, (_, _) =>
            {
                Assert.Equal(field, f.DataBytes().Take(26));
                Assert.Equal(101UL, ((Human.DrawData*)f.Data)->Equipments[1].Value);
                return 1;
            }));
        });
        Assert.Equal(before, f.DataBytes());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SetupConsumesPinnedCustomizeAfterCreateListenerReplacementAndRestoresInput(bool throwDuringSetup)
    {
        using var f = new NativeInputs();
        byte[] selected = [5, 1, 1, 100, 9, 2, 186, 0, 169, 81, 92, 106, 18, 0, 1, 81, 1, 5, 2, 131, 54, 100, 0, 100, 1, 135];
        byte[] replacement = [5, 1, 1, 100, 9, 2, 186, 0, 240, 81, 92, 174, 18, 0, 1, 81, 1, 5, 2, 131, 45, 100, 0, 100, 1, 135];
        var request = AppearanceData.Create(0, ModelCategory.Human, 0,
            AppearanceCompleteness.Complete, selected, new ulong[10]);
        new Span<byte>((void*)f.Data, sizeof(Human.DrawData)).Fill(0x6B);
        replacement.CopyTo(new Span<byte>((void*)f.Data, 26));
        var before = f.DataBytes();
        var calls = 0;
        var failure = new InvalidOperationException("setup failed");
        nint Create() => HumanHeadInputOverride.Invoke(request, () =>
            HumanHeadInputOverride.Dispatch(f.Human, f.Data, (_, data) =>
            {
                calls++;
                Assert.Equal(selected, new ReadOnlySpan<byte>((void*)data, 26).ToArray());
                Assert.Equal(before.Skip(26), f.DataBytes().Skip(26));
                if (throwDuringSetup)
                    throw failure;
                return 1;
            }));
        if (throwDuringSetup)
            Assert.Same(failure, Assert.Throws<InvalidOperationException>(() => Create()));
        else
            Assert.Equal((nint)1, Create());
        Assert.Equal(1, calls);
        Assert.Equal(before, f.DataBytes());
        // The selected value remains owned by the pin; no normalization to the listener result.
        Assert.Equal(selected, request.Customize);
    }

    [Fact]
    public void CustomizeOnlyDoesNotAcquireHeadAndNestedCreateDoesNotAcquireCustomize()
    {
        using var f = new NativeInputs();
        var selected = Enumerable.Repeat((byte)19, 26).ToArray();
        var request = AppearanceData.Create(0, ModelCategory.Human, 0,
            AppearanceCompleteness.Complete, selected, Array.Empty<ulong>());
        var before = f.DataBytes();
        var pendingBefore = f.PendingBytes();
        HumanHeadInputOverride.Invoke(request, () =>
        {
            HumanHeadInputOverride.Invoke(null, () => HumanHeadInputOverride.Dispatch(f.Human, f.Data, (_, _) =>
            {
                Assert.Equal(before, f.DataBytes());
                return 1;
            }));
            HumanHeadInputOverride.Dispatch(f.Human, f.Data, (_, _) =>
            {
                Assert.Equal(selected, f.DataBytes().Take(26));
                return 1;
            });
            HumanHeadInputOverride.Dispatch(f.Human, f.Data, (_, _) =>
            {
                Assert.Equal(before, f.DataBytes());
                return 1;
            });
            return 0;
        });
        Assert.Equal(before, f.DataBytes());
        Assert.Equal(pendingBefore, f.PendingBytes());
        Assert.Equal(0xA0u, f.Flags);
    }

    [Theory]
    [InlineData(0UL, 1)]
    [InlineData(123456UL, 1)]
    [InlineData(0UL, 0)]
    public void NestedSetterHatReplacementIsOverwrittenInPendingHeadBeforeCreateReturns(ulong head, int result)
    {
        using var f = new NativeInputs();
        var pendingBefore = f.PendingBytes();
        var humanBefore = f.HumanBytes();
        var dataBefore = f.DataBytes();
        var calls = 0;
        Assert.Equal((nint)987, HumanHeadInputOverride.Invoke(Payload(head), () =>
        {
            var actual = HumanHeadInputOverride.Dispatch(f.Human, f.Data, (human, data) =>
            {
                Assert.Equal(f.Human, human);
                Assert.Equal(f.Data, data);
                calls++;
                // The escaped path: a setter inside setup replaces the zero head.
                f.PendingHead = 66202;
                return (byte)result;
            });
            Assert.Equal((byte)result, actual);
            Assert.Equal(head, f.PendingHead);
            Assert.Equal(0xA1u, f.Flags);
            return 987;
        }));
        BitConverter.GetBytes(head).CopyTo(pendingBefore, 0);
        BitConverter.GetBytes(0xA1u).CopyTo(humanBefore, 0xA3C);
        Assert.Equal(pendingBefore, f.PendingBytes());
        Assert.Equal(humanBefore, f.HumanBytes());
        Assert.Equal(dataBefore, f.DataBytes());
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(false, false, true, 0UL)]
    [InlineData(false, false, false, 0UL)]
    [InlineData(true, false, true, 131987UL)]
    [InlineData(null, false, false, 131987UL)]
    [InlineData(true, true, true, 0UL)]
    [InlineData(false, true, false, 131987UL)]
    public void HumanRecreationPassesHeadVisibilityToCreateAndPendingSlot(
        bool? selectedVisible, bool usesGameHeadSettings, bool gameHatHidden, ulong expectedHead)
    {
        using var f = new NativeInputs();
        var selected = Payload(131987) with { HatVisible = selectedVisible, UsesGameHeadSettings = usesGameHeadSettings };
        var drawAppearance = NativeDrawObjectInjector.PrepareHeadForDraw(selected, gameHatHidden);
        var equipment = stackalloc ulong[10];
        var slots = new Span<ulong>(equipment, 10);
        slots.Fill(42);

        NativeDrawObjectInjector.InvokeWithTemporaryCreateBuffers(
            drawAppearance, f.Data, (nint)equipment, (_, address) =>
            {
                Assert.Equal(expectedHead, ((ulong*)address)[0]);
                Assert.Equal(selected.Equipment[1], ((ulong*)address)[1]);
                return HumanHeadInputOverride.Invoke(drawAppearance, () =>
                    HumanHeadInputOverride.Dispatch(f.Human, f.Data, (_, _) =>
                    {
                        f.PendingHead = 66202;
                        return 1;
                    }));
            });

        Assert.Equal(expectedHead, f.PendingHead);
        Assert.Equal(0xA1u, f.Flags);
        Assert.Equal(Enumerable.Repeat(42UL, slots.Length), slots.ToArray());
        Assert.Equal(131987UL, selected.Equipment[0]);
        Assert.Equal(selectedVisible, selected.HatVisible);
        Assert.Equal(usesGameHeadSettings ? null : selectedVisible, drawAppearance.HatVisible);
    }

    [Fact]
    public void NestedUnrelatedCreateAndRepeatedSetupDoNotAcquireTheHeadOverride()
    {
        using var f = new NativeInputs();
        var calls = 0;
        void Dispatch() => HumanHeadInputOverride.Dispatch(f.Human, f.Data, (_, _) => { calls++; return 1; });
        f.PendingHead = 66202;
        Dispatch();
        Assert.Equal(66202UL, f.PendingHead);
        HumanHeadInputOverride.Invoke(Payload(0), () =>
        {
            HumanHeadInputOverride.Invoke(null, () => { Dispatch(); return 0; });
            Assert.Equal(66202UL, f.PendingHead);
            Dispatch();
            Assert.Equal(0UL, f.PendingHead);
            f.PendingHead = 55;
            Dispatch();
            Assert.Equal(55UL, f.PendingHead);
            return 0;
        });
        Dispatch();
        Assert.Equal(55UL, f.PendingHead);
        Assert.Equal(5, calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MissingHumanEquipmentOrNonHumanWithEquipmentPassesThrough(bool nonHuman)
    {
        using var f = new NativeInputs();
        f.PendingHead = 66202;
        var request = AppearanceData.Create(1, nonHuman ? ModelCategory.Monster : ModelCategory.Human,
            1, AppearanceCompleteness.ModelOnly, Array.Empty<byte>(),
            nonHuman ? new ulong[10] : Array.Empty<ulong>());
        HumanHeadInputOverride.Invoke(request, () =>
        {
            return HumanHeadInputOverride.Dispatch(f.Human, f.Data, (_, _) => 1);
        });
        Assert.Equal(66202UL, f.PendingHead);
        Assert.Equal(0xA0u, f.Flags);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExceptionsClearScopeAndDoNotWriteUnfinishedModel(bool duringSetup)
    {
        using var f = new NativeInputs();
        f.PendingHead = 66202;
        var calls = 0;
        var failure = new InvalidOperationException("native test failure");
        Assert.Same(failure, Assert.Throws<InvalidOperationException>(() =>
            HumanHeadInputOverride.Invoke(Payload(0), () =>
            {
                if (duringSetup)
                    HumanHeadInputOverride.Dispatch(0, f.Data, (_, _) => { calls++; throw failure; });
                throw failure;
            })));
        Assert.Equal(duringSetup ? 1 : 0, calls);
        HumanHeadInputOverride.Dispatch(f.Human, f.Data, (_, _) => 1);
        Assert.Equal(66202UL, f.PendingHead);
        Assert.Equal(0xA0u, f.Flags);
    }

    private static AppearanceData Payload(ulong head)
        => AppearanceData.Create(0, ModelCategory.Human, 1030098, AppearanceCompleteness.Complete,
            new byte[26], Enumerable.Repeat(1UL, 10).Select((value, index) => index == 0 ? head : value));

    private sealed class NativeInputs : IDisposable
    {
        internal nint Human { get; } = (nint)NativeMemory.AllocZeroed((nuint)sizeof(Human));
        internal nint Data { get; } = (nint)NativeMemory.AllocZeroed((nuint)sizeof(Human.DrawData));
        private readonly nint pending = (nint)NativeMemory.AllocZeroed(0x180);
        internal NativeInputs()
        {
            new Span<byte>((void*)pending, 0x180).Fill(42);
            ((Human*)Human)->ChangedEquipData = (byte*)pending;
            Flags = 0xA0;
        }
        internal ulong PendingHead { get => *(ulong*)pending; set => *(ulong*)pending = value; }
        internal uint Flags { get => ((Human*)Human)->SlotNeedsUpdateBitfield; set => ((Human*)Human)->SlotNeedsUpdateBitfield = value; }
        internal byte[] PendingBytes() => new ReadOnlySpan<byte>((void*)pending, 0x180).ToArray();
        internal byte[] HumanBytes() => new ReadOnlySpan<byte>((void*)Human, sizeof(Human)).ToArray();
        internal byte[] DataBytes() => new ReadOnlySpan<byte>((void*)Data, sizeof(Human.DrawData)).ToArray();
        public void Dispose() { NativeMemory.Free((void*)pending); NativeMemory.Free((void*)Data); NativeMemory.Free((void*)Human); }
    }
}
