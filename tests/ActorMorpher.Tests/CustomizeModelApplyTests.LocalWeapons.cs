using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using ActorMorpher.Actors;
using ActorMorpher.Appearance;
using ActorMorpher.BulkOutfit;
using ActorMorpher.Interop;
using ActorMorpher.Localization;
using Dalamud.Game;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using Lumina.Excel;
using Newtonsoft.Json;
using Xunit;

namespace ActorMorpher.Tests;

// This fixture temporarily supplies the plugin's static Dalamud services in the test process.
[Collection(nameof(NativeCustomizeUpdateCollection))]
public sealed partial class CustomizeModelApplyTests
{
    private const byte Fisher = 18;
    private const byte Miner = 16;
    private const ulong Rod = 12885629985UL;
    private const ulong Pick = 12885629785UL;

    [Theory]
    [InlineData(11, "remove")]
    [InlineData(12, "shared")]
    [InlineData(11, "dye")]
    [InlineData(11, "same-job")]
    [InlineData(1, "armor")]
    public void QueuedWeaponChangesCheckTheOriginalPlayerJobBeforeWriting(int slot, string action)
    {
        using var client = new PlayerServices();
        using var fixture = new Fixture();
        var copy = LocalCopy(fixture.Desired);
        PublishSnapshot(fixture, copy);
        var plugin = fixture.Plugin;
        var shared = new EquipmentChoice(new(slot, 9005, 0, WeaponModel: 9005), "Shared", 1);
        var choices = new ConcurrentDictionary<(ClientLanguage, uint, int), EquipmentChoice[]>();
        choices[(ClientLanguage.English, Fisher, slot)] = [shared];
        choices[(ClientLanguage.English, Miner, slot)] = [shared];
        Set(plugin, "weaponChoices", choices);
        Set(plugin, "weaponSelections",
            new ConcurrentQueue<(ActorSnapshot, EquipmentChoiceKey, int?, DyeColor?, bool, byte?)>());
        Set(plugin, "<Localizer>k__BackingField", new Localizer(new Configuration(), client.Client));
        var pins = new PinnedOutfitStore(new Configuration(), () => { }, () => 1);
        Set(plugin, "pinnedOutfitStore", pins);
        var entry = Assert.Single(fixture.Registry.Entries);
        Assert.Equal((1, 0), pins.PinCurrent([entry], _ => fixture.Desired));
        if (action is "dye" or "same-job")
            Assert.True(plugin.SetActorWeaponDye(copy.LogicalKey, false, 0, new(1, 0, 0), false, out _));
        else if (action == "armor")
            Assert.True(plugin.SetActorDye(copy.LogicalKey, OutfitSlot.Body, 0, new(1, 0, 0), false, out _));
        else
            Assert.True(plugin.SelectEquipment(action == "remove" ? new(slot, 0, 0) : shared.Key,
                copy.LogicalKey, out _));

        client.Job = action == "same-job" ? Fisher : Miner;
        if (action == "shared") Assert.True(WeaponSelection.CanSelect(shared.Key, plugin.GetEquipmentChoices(slot)));
        // A missing draw object ends the test at capture. Only matching weapons and armor should get that far.
        var reachedCapture = false;
        Set(fixture.Registry, "objectTable", NativeOutfitMemoryTests.PasteStub.Create<IObjectTable>(_ =>
        {
            reachedCapture = true;
            return null;
        }));
        typeof(Plugin).GetMethod("ProcessWeaponSelections", Flags)!.Invoke(plugin, null);
        Assert.Equal(action is "same-job" or "armor", reachedCapture);
        if (!reachedCapture) Assert.Equal(plugin.Localizer[TextKey.WeaponJobMismatch], plugin.WeaponSelectionStatus);
        Assert.False(Get<ActorAppearancePersistence>(plugin, "appearancePersistence").HasWeaponOverride(entry.Key));
        Assert.True(pins.TryGetAppearance(entry, out var saved));
        Assert.Equal(fixture.Desired, saved);
    }

    [Theory]
    [InlineData("model")]
    [InlineData("customize")]
    [InlineData("paste")]
    [InlineData("partial-paste")]
    [InlineData("armor-only")]
    public unsafe void LocalHumanRedrawKeepsTheCaptureJobThroughCompletionAndHistory(string action)
    {
        using var client = new PlayerServices();
        using var fixture = new Fixture();
        var state = Get<ActorAppearancePersistence>(fixture.Plugin, "appearancePersistence");
        var live = fixture.Actor.CurrentAppearance! with
        {
            Mainhand = Rod, Offhand = 0, HatVisible = true, VisorToggled = false,
            MainhandDyes = new(new(1, 0, 0), null),
        };
        var source = fixture.Desired with
        {
            Mainhand = Rod, Offhand = 0, MainhandDyes = live.MainhandDyes,
            Equipment = live.Equipment.SetItem(1, 0x100025), HatVisible = false, VisorToggled = true,
        };
        var copy = LocalCopy(live);
        PublishSnapshot(fixture, copy);
        var capture = NativeDrawObjectInjector.ResolveWeaponActor(client.Objects, copy);
        Assert.Equal(Fisher, capture.LocalWeaponJob);
        var paste = action is "paste" or "partial-paste" or "armor-only";
        if (action == "model")
        {
            Assert.True(fixture.Plugin.TryApplyModel(copy.LogicalKey,
                fixture.Model with { ModelAppearance = source }, out _, out _));
        }
        else if (paste)
        {
            if (action != "partial-paste") state.RecordModel(capture, live);
            Assert.True(EquipmentCopyData.TryCreate(source, out var data));
            if (action == "armor-only") data = EquipmentCopyData.FromOutfit(data.Outfit);
            var desired = data.ApplyTo(live).WithCapturedWeaponJob(capture.LocalWeaponJob);
            Assert.True(fixture.Service.TryApplyEquipmentPaste(copy, desired, _ => null, out var operation, out _));
            Get<Dictionary<Guid, (EquipmentCopyData, OutfitData?)>>(fixture.Plugin, "equipmentCopyOperations")
                .Add(operation, (data, action == "partial-paste" ? EquipmentDisplayFormatting.CreateHumanOutfit(live) : null));
        }
        else
        {
            var draft = state.CreateCustomizeDraft(capture, live);
            Assert.True(CustomizeCopyData.TryCreate(source, out var customization));
            draft.Paste(customization);
            var request = new CustomizeLiveRequest(Guid.NewGuid(), draft.Actor, draft.Representation,
                draft.ToCustomize(), draft.ToColorOverrides());
            var desired = request.CreateAppearance(live).WithCapturedWeaponJob(capture.LocalWeaponJob);
            Assert.False(CustomizeLiveRequest.CanApplyCustomizeDirectly(live, desired));
            Assert.True(fixture.Service.TryApply(copy, desired, out var operation, out _));
            Get<Dictionary<Guid, Guid>>(fixture.Plugin, "customizeOperations").Add(operation, request.RequestId);
        }
        fixture.Redraw.ProcessNextFrame();
        var queued = fixture.Redraw.Current!.Desired;
        Assert.Equal(Fisher, queued.CapturedWeaponJob);
        Assert.DoesNotContain("CapturedWeaponJob", JsonConvert.SerializeObject(queued));
        Assert.Equal(Rod, queued.ForWeaponJob(Fisher).Mainhand);

        client.Job = Miner;
        var miner = NativeDrawObjectInjector.ResolveWeaponActor(client.Objects, copy with
        {
            CurrentAppearance = live with { Mainhand = Pick, Offhand = 33, MainhandDyes = default },
        });
        Assert.Equal(Miner, miner.ClassJob);
        PublishSnapshot(fixture, miner);
        var entry = Assert.Single(fixture.Registry.Entries);
        var pins = new PinnedOutfitStore(new Configuration(), () => { }, () => 1);
        Set(fixture.Plugin, "pinnedOutfitStore", pins);
        if (paste) Assert.Equal((1, 0), pins.PinCurrent([entry], _ => miner.CurrentAppearance));
        var effective = queued.ForWeaponJob(miner.ClassJob);
        Assert.Null(effective.Mainhand);
        Assert.Null(effective.Offhand);
        Assert.Equal(default, effective.MainhandDyes);
        Character native = default;
        native.DrawData.Weapon(DrawDataContainer.WeaponSlot.MainHand).ModelId.Value = Pick;
        NativeDrawObjectInjector.SubstituteBacking(&native, effective);
        Assert.Equal(Pick, native.DrawData.Weapon(DrawDataContainer.WeaponSlot.MainHand).ModelId.Value);

        // The service completes with the original request, not the sanitized draw payload.
        fixture.Finish();
        Assert.True(fixture.Service.LastSucceeded);
        Assert.Same(queued, fixture.Backend.Rendered);
        var published = Assert.Single(fixture.Registry.Entries).Current.CurrentAppearance!;
        Assert.True(published.Mainhand is null or Pick);
        Assert.Null(published.CapturedWeaponJob);
        Assert.Null(published.PinnedWeaponScope);
        var history = Assert.Single(state.GetAbsentModifiedActors([], []));
        Assert.Equal(Miner, history.Current.ClassJob);
        Assert.True(history.Current.CurrentAppearance!.Mainhand is null or Pick);
        Assert.True(state.CaptureAbsentPinAppearance(history)!.Mainhand is null or Pick);
        var now = state.GetCreateAppearance(miner, 0, out _)!;
        Assert.Null(now.Mainhand);
        Assert.Null(now.Offhand);
        Assert.Equal(default, now.MainhandDyes);
        Assert.Null(now.CapturedWeaponJob);
        var returned = state.GetCreateAppearance(capture, 0, out _)!;
        Assert.Equal(Rod, returned.Mainhand);
        Assert.Equal(0UL, returned.Offhand);
        Assert.Equal(live.MainhandDyes, returned.MainhandDyes);
        Assert.Equal(action == "model", state.HasLocalModelSearchAppearance(copy.LogicalKey));
        if (paste)
        {
            Assert.True(pins.TryGetAppearance(entry, out var saved));
            Assert.Equal(Pick, saved.Mainhand);
            Assert.Equal(33UL, saved.Offhand);
            Assert.Equal(default, saved.MainhandDyes);
            Assert.Equal(source.Equipment[1], saved.Equipment[1]);
            Assert.Equal(source.Equipment[1], now.Equipment[1]);
        }
        else
        {
            Assert.Equal<byte>(source.Customize, now.Customize);
            Assert.Equal<CustomizeColorOverride>(source.CustomizeColors, now.CustomizeColors);
        }
    }

    private static ActorSnapshot LocalCopy(AppearanceData live)
        => new(new(0, 101, 102, 0, ObjectKind.Pc, 30), new(201, 202, 203, true, 30),
            "Local copy", ObjectKind.Pc, 0, 0, 1, 1, 1, 0, 100, false, CurrentAppearance: live);

    private static void PublishSnapshot(Fixture fixture, ActorSnapshot actor)
        => Set(fixture.Registry, "entries", new ActorEntry[]
            { new(actor.LogicalKey, actor.Name, actor.ObjectKind, true, [actor]) });

    private sealed class PlayerServices : IDisposable
    {
        private static readonly PropertyInfo ObjectTable = typeof(Plugin).GetProperty("ObjectTable", BindingFlags.Static | BindingFlags.NonPublic)!;
        private static readonly PropertyInfo ClientState = typeof(Plugin).GetProperty("ClientState", BindingFlags.Static | BindingFlags.NonPublic)!;
        private readonly object? oldObjects = ObjectTable.GetValue(null);
        private readonly object? oldClient = ClientState.GetValue(null);
        public readonly IClientState Client = NativeOutfitMemoryTests.PasteStub.Create<IClientState>(name => name switch
        {
            "get_IsGPosing" => false, "get_ClientLanguage" => ClientLanguage.English,
            _ => throw new InvalidOperationException(name),
        });
        public readonly IObjectTable Objects;
        public byte Job = Fisher;

        public PlayerServices()
        {
            var local = NativeOutfitMemoryTests.PasteStub.Create<IPlayerCharacter>(name => name switch
            {
                "get_GameObjectId" => 101UL, "get_Address" => nint.Zero,
                "get_ClassJob" => new RowRef<Lumina.Excel.Sheets.ClassJob>(null!, Job, Lumina.Data.Language.English),
                _ => throw new InvalidOperationException(name),
            });
            Objects = NativeOutfitMemoryTests.PasteStub.Create<IObjectTable>(name =>
                name == "get_LocalPlayer" ? local : throw new InvalidOperationException(name));
            ObjectTable.SetValue(null, Objects);
            ClientState.SetValue(null, Client);
        }

        public void Dispose()
        {
            ClientState.SetValue(null, oldClient);
            ObjectTable.SetValue(null, oldObjects);
        }
    }
}
