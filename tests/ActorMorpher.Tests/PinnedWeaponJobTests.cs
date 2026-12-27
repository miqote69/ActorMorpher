using System;
using System.Collections.Immutable;
using System.Linq;
using ActorMorpher.Actors;
using ActorMorpher.Appearance;
using ActorMorpher.BulkOutfit;
using ActorMorpher.Interop;
using Dalamud.Game.ClientState.Objects.Enums;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Xunit;

namespace ActorMorpher.Tests;

public sealed class PinnedWeaponJobTests
{
    private const byte Pictomancer = 42;
    private const byte Paladin = 19;
    private const byte WhiteMage = 24;
    private const byte Fisher = 18;
    private const byte Miner = 16;
    private const ulong Rod = 12885629985UL;
    private const ulong Pick = 12885629785UL;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public unsafe void FirstUnpinnedHairEditKeepsHairAndLeavesTheMinersPickAlone(bool freeColor)
    {
        var state = new ActorAppearancePersistence();
        var current = Appearance(Rod, 0) with { HatVisible = false, ModelScale = 1.2f };
        var fisher = Actor(Fisher, current).Current;
        var draft = state.CreateCustomizeDraft(fisher, current);
        if (freeColor) draft.SetColor(10, new(.2f, .4f, .6f));
        else draft.SetValue(10, 77);
        var request = new CustomizeLiveRequest(Guid.NewGuid(), draft.Actor, draft.Representation,
            draft.ToCustomize(), draft.ToColorOverrides());
        var desired = request.CreateAppearance(current);
        Assert.Equal(freeColor, request.CanApplyColorsDirectly(current, desired));
        Assert.True(CustomizeLiveRequest.CanApplyCustomizeDirectly(current, desired));
        state.RecordModel(fisher, desired);

        var miner = Actor(Miner, Appearance(Pick, 33)).Current;
        var create = state.GetCreateAppearance(miner, 0, out var partial)!;
        Assert.False(partial);
        Assert.Null(create.Mainhand);
        Assert.Null(create.Offhand);
        Assert.Equal(default, create.MainhandDyes);
        Assert.Equal(default, state.GetWeaponDyes(miner, false, Rod));
        Assert.Equal(desired.Customize, create.Customize);
        Assert.Equal(desired.CustomizeColors, create.CustomizeColors);
        Assert.Equal(desired.Equipment, create.Equipment);
        Assert.Equal(desired.ModelScale, create.ModelScale);
        Assert.False(create.HatVisible);
        Assert.Equal(Pick, state.GetRetainedAppearance(miner)!.Mainhand);
        Character native = default;
        native.DrawData.Weapon(DrawDataContainer.WeaponSlot.MainHand).ModelId.Value = Pick;
        native.DrawData.Weapon(DrawDataContainer.WeaponSlot.OffHand).ModelId.Value = 33;
        NativeDrawObjectInjector.SubstituteBacking(&native, create);
        Assert.Equal(Pick, native.DrawData.Weapon(DrawDataContainer.WeaponSlot.MainHand).ModelId.Value);
        Assert.Equal(33UL, native.DrawData.Weapon(DrawDataContainer.WeaponSlot.OffHand).ModelId.Value);
        var returned = state.GetCreateAppearance(fisher, 0, out _)!;
        Assert.Equal(Rod, returned.Mainhand);
        Assert.Equal(0UL, returned.Offhand);
        Assert.Equal(current.MainhandDyes, returned.MainhandDyes);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void IndependentHandJobsSurviveArmorOnlyPasteAndAbsentActorRepinning(bool hasModel, bool removeOffhand)
    {
        var config = new Configuration();
        var store = Store(config);
        var state = new ActorAppearancePersistence(() => 1, store.GetWeaponPinScope);
        var fisher = Actor(Fisher, Appearance(Rod, 31)).Current;
        var miner = Actor(Miner, Appearance(Pick, 32) with { MainhandDyes = default }).Current;
        if (hasModel) state.RecordModel(fisher, fisher.CurrentAppearance!);
        var red = new WeaponDyes(new(1, 0, 0), null);
        var blue = removeOffhand ? default : new WeaponDyes(null, new(0, 0, 1));
        var offhand = removeOffhand ? 0UL : 43UL | (7UL << 48);
        var dyedRod = Rod | (4UL << 56);
        state.RecordWeapon(fisher, false, dyedRod, red);
        state.RecordWeapon(miner, true, offhand, blue);
        var armor = EquipmentDisplayFormatting.CreateHumanOutfit(miner.CurrentAppearance! with
        {
            Equipment = Enumerable.Repeat(0x100025UL, 10).ToImmutableArray(),
        })!;
        Plugin.RecordEquipmentCopy(state, miner, EquipmentCopyData.FromOutfit(armor),
            hasModel ? null : EquipmentDisplayFormatting.CreateHumanOutfit(miner.CurrentAppearance!), Miner);

        // A draw/readback snapshot may lose its local flag after the edit.
        var copy = miner with { IsLocalPlayer = false };
        var now = state.GetCreateAppearance(copy, 0, out var partial)!;
        Assert.Equal(!hasModel, partial);
        Assert.Equal(0x100025UL, now.Equipment[1]);
        Assert.Null(now.Mainhand);
        Assert.Equal(default, now.MainhandDyes);
        Assert.Equal(default, state.GetWeaponDyes(copy, false, Rod));
        Assert.Equal(offhand, now.Offhand);
        Assert.Equal(blue, now.OffhandDyes);
        var returned = state.GetCreateAppearance(fisher, 0, out _)!;
        Assert.Equal(dyedRod, returned.Mainhand);
        Assert.Equal(red, state.GetWeaponDyes(fisher, false, Rod));
        Assert.Null(returned.Offhand);
        Assert.Equal(default, returned.OffhandDyes);
        Assert.Equal(default, state.GetWeaponDyes(fisher, true, offhand));

        Assert.Equal((1, 0), Plugin.PinModifiedActors(store, state, [], _ => false,
            _ => throw new InvalidOperationException()));
        var pin = Assert.Single(config.PinnedOutfitsByCharacter[1]);
        Assert.Equal(Miner, pin.WeaponClassJob);
        Assert.True(pin.Appearance!.Mainhand is null or Pick);
        Assert.Equal(default, pin.Appearance.MainhandDyes);
        Assert.Equal(offhand, pin.Appearance.Offhand);
        Assert.Equal(blue, pin.Appearance.OffhandDyes);
    }

    [Theory]
    [InlineData(Fisher)]
    [InlineData(Miner)]
    public void EquipmentRestorePreservesCustomizeOriginalsModelAndOtherJobWeapons(byte job)
    {
        var store = Store(new Configuration());
        var state = new ActorAppearancePersistence();
        var original = Appearance(Rod, 0);
        var edited = original with
        {
            ModelCharaId = 72, ModelScale = 1.3f, ExtendedHeight = 141, ExtendedBust = 123,
            Customize = original.Customize.SetItem(10, 77), CustomizeColors = [new(10, .1f, .2f, .3f)],
        };
        var fisher = Actor(Fisher, edited);
        state.RememberOriginalCustomize(state.CreateCustomizeDraft(fisher.Current, original));
        state.RecordModel(fisher.Current, edited, Fisher);
        Assert.True(state.ReleaseModelSearchHeadSettings(fisher.Key, out _));
        store.PinCurrent([fisher], _ => edited);
        var active = Actor(job, Appearance(Pick, 33));
        var armor = EquipmentDisplayFormatting.CreateHumanOutfit(original with
            { Equipment = original.Equipment.SetItem(1, 0x100025UL) })!;
        var equipment = EquipmentCopyData.FromOutfit(armor, Pick, 33, default, default);
        state.RestoreEquipment(active.Current, equipment);
        store.RestoreEquipment(active, equipment, job);

        var retained = state.GetModel(fisher.Key)!;
        Assert.True(state.HasLocalModelSearchAppearance(fisher.Key));
        Assert.True(retained.UsesGameHeadSettings);
        Assert.Equal(original.Customize, state.CreateCustomizeDraft(active.Current, retained).Original);
        Assert.True(store.TryGetAppearance(active, out var pin));
        foreach (var saved in new[] { retained, pin })
        {
            Assert.Equal(edited.ModelCharaId, saved.ModelCharaId);
            Assert.Equal(edited.ModelScale, saved.ModelScale);
            Assert.Equal(edited.Customize, saved.Customize);
            Assert.Equal(edited.CustomizeColors, saved.CustomizeColors);
            Assert.Equal(edited.ExtendedHeight, saved.ExtendedHeight);
            Assert.Equal(edited.ExtendedBust, saved.ExtendedBust);
            Assert.Equal(0x100025UL, saved.Equipment[1]);
            Assert.Equal(job == Fisher ? Pick : Rod, saved.Mainhand);
            Assert.Equal(job == Fisher ? 33UL : 0UL, saved.Offhand);
            Assert.Equal(job == Fisher ? default : edited.MainhandDyes, saved.MainhandDyes);
        }
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void EquipmentRestoreOnAnotherJobDoesNotCopyItsOffhandIntoAnAbsentPin(bool hasModel, bool local)
    {
        var config = new Configuration();
        var store = Store(config);
        var state = new ActorAppearancePersistence(() => 1, store.GetWeaponPinScope);
        var saved = Appearance(Rod, 0);
        var fisher = Actor(Fisher, saved).Current with { IsLocalPlayer = local };
        if (hasModel) state.RecordModel(fisher, saved);
        state.RecordWeapon(fisher, false, Rod, saved.MainhandDyes);
        var game = Appearance(Pick, 33) with { Equipment = saved.Equipment.SetItem(1, 0x100025UL) };
        var miner = Actor(Miner, game).Current with { IsLocalPlayer = local };
        var armor = EquipmentDisplayFormatting.CreateHumanOutfit(game)!;
        state.RestoreEquipment(miner, EquipmentCopyData.FromOutfit(armor, Pick, 33, default, new(null, new(0, 0, 1))));
        var current = state.GetCreateAppearance(miner, 0, out _)!;
        Assert.Null(current.Mainhand);
        Assert.Null(current.Offhand);
        Assert.Equal(default, current.MainhandDyes);
        Assert.Equal(default, current.OffhandDyes);

        Assert.Equal((1, 0), Plugin.PinModifiedActors(store, state, [], _ => false,
            _ => throw new InvalidOperationException()));
        var pin = Assert.Single(config.PinnedOutfitsByCharacter[1]);
        Assert.Equal(Fisher, pin.WeaponClassJob);
        Assert.Equal(game.Equipment[1], pin.Appearance!.Equipment[1]);
        Assert.Equal(saved.Offhand, pin.Appearance.Offhand);
        Assert.Equal(saved.OffhandDyes, pin.Appearance.OffhandDyes);
        Assert.Equal(saved.Mainhand, pin.Appearance.Mainhand);
        Assert.Equal(saved.MainhandDyes, pin.Appearance.MainhandDyes);
    }

    [Fact]
    public void EquipmentRestoreKeepsRestoredArmorAndOffhandWhenRepinningAnAbsentActor()
    {
        var config = new Configuration();
        var store = Store(config);
        var state = new ActorAppearancePersistence(() => 1, store.GetWeaponPinScope);
        var fisher = Actor(Fisher, Appearance(Rod, 0)).Current;
        var original = Appearance(Pick, 33) with { MainhandDyes = default };
        var miner = Actor(Miner, original).Current;
        var armor = EquipmentDisplayFormatting.CreateHumanOutfit(original)!;
        var changed = original with
        {
            Equipment = original.Equipment.SetItem(1, 0x100025UL),
            Offhand = 99, OffhandDyes = new(null, new(0, 0, 1)),
        };
        state.RecordWeapon(fisher, false, Rod, fisher.CurrentAppearance!.MainhandDyes);
        state.RecordWeapon(miner, true, 99, changed.OffhandDyes);
        state.Outfits.SetDesired(miner.LogicalKey, armor, EquipmentDisplayFormatting.CreateHumanOutfit(changed)!);
        var edited = miner with { CurrentAppearance = changed };
        state.RecordWeapon(edited, true, 100);
        state.Outfits.CompleteRestore(miner.LogicalKey);
        state.RestoreEquipment(edited, EquipmentCopyData.FromOutfit(armor, Pick, 33, default, default));
        Assert.Equal(Rod, state.GetCreateAppearance(fisher, 0, out _)!.Mainhand);

        Assert.Equal((1, 0), Plugin.PinModifiedActors(store, state, [], _ => false,
            _ => throw new InvalidOperationException()));
        var pin = Assert.Single(config.PinnedOutfitsByCharacter[1]);
        Assert.Equal(Miner, pin.WeaponClassJob);
        Assert.Equal(original.Equipment[1], pin.Appearance!.Equipment[1]);
        Assert.Equal(original.Offhand, pin.Appearance.Offhand);
        Assert.Equal(default, pin.Appearance.OffhandDyes);
        Assert.Equal(original.Customize, pin.Appearance.Customize);
        Assert.Null(pin.Appearance.Mainhand);
    }

    [Fact]
    public void EquipmentRestoreClearsOnlyTheCurrentJobsPartialWeaponEditWithoutCreatingAModel()
    {
        var state = new ActorAppearancePersistence();
        var fisher = Actor(Fisher, Appearance(Rod, 0)).Current;
        var miner = Actor(Miner, Appearance(Pick, 33)).Current;
        state.RecordWeapon(fisher, false, Rod);
        state.RecordWeapon(miner, true, 99);
        var armor = EquipmentDisplayFormatting.CreateHumanOutfit(miner.CurrentAppearance!)!;
        var equipment = EquipmentCopyData.FromOutfit(armor, Pick, 33, default, default);
        state.RestoreEquipment(miner, equipment);
        Assert.Null(state.GetModel(miner.LogicalKey));
        Assert.Equal(Rod, state.GetCreateAppearance(fisher, 0, out _)!.Mainhand);
        Assert.Null(state.GetCreateAppearance(miner, 0, out _)!.Offhand);
        state.RestoreEquipment(fisher, equipment);
        Assert.Null(state.GetCreateAppearance(fisher, 0, out _));
    }

    [Fact]
    public void ResettingCustomizeAfterAJobChangeCapturesTheNewWeaponsWhenPromotingAPartialEdit()
    {
        var state = new ActorAppearancePersistence();
        var fisher = Actor(Fisher, Appearance(Rod, 0)).Current;
        state.RecordWeapon(fisher, false, Rod, fisher.CurrentAppearance!.MainhandDyes);
        var oldDraft = state.CreateCustomizeDraft(fisher, fisher.CurrentAppearance);
        state.RememberOriginalCustomize(oldDraft);
        var live = Appearance(Pick, 33) with
        {
            Customize = oldDraft.Original.SetItem(10, 77), MainhandDyes = default,
        };
        var miner = Actor(Miner, live).Current;
        var draft = state.CreateCustomizeDraft(miner, live);
        draft.Reset();
        state.RecordModel(miner, draft.CreateAppearance(live));
        var now = state.GetCreateAppearance(miner, 0, out var partial)!;
        Assert.False(partial);
        Assert.Equal<byte>(oldDraft.Original, now.Customize);
        Assert.Equal(Pick, now.Mainhand);
        Assert.Equal(33UL, now.Offhand);
        Assert.Equal(default, now.MainhandDyes);
        var returned = state.GetCreateAppearance(fisher, 0, out _)!;
        Assert.Null(returned.Mainhand);
        Assert.Null(returned.Offhand);
        Assert.Equal(default, state.GetWeaponDyes(fisher, false, Rod));
    }

    [Theory]
    [InlineData(ObjectKind.Companion)]
    [InlineData(ObjectKind.EventNpc)]
    [InlineData(ObjectKind.Pc)]
    public void UnrelatedActorsKeepTheirManualWeaponsWhenTheLocalPlayerChangesJobs(ObjectKind kind)
    {
        var state = new ActorAppearancePersistence();
        var actor = Actor(WhiteMage, Appearance(11, 12), kind).Current with { IsLocalPlayer = false };
        var current = (actor with { ClassJob = Paladin }).WithLocalWeaponJob(999, 456, Miner);
        Assert.Null(current.LocalWeaponJob);
        Assert.True(Plugin.WeaponJobMatches(11, actor.LocalWeaponJob, current.ClassJob));
        state.RecordWeapon(actor, false, 11, actor.CurrentAppearance!.MainhandDyes);
        Assert.Equal(11UL, state.GetCreateAppearance(current, 0, out _)!.Mainhand);
        Assert.Equal(actor.CurrentAppearance.MainhandDyes, state.GetWeaponDyes(current, false, 11));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void UnspecifiedHandsDoNotTriggerRedrawOrMaskOtherChanges(bool pinMain, bool pinOff)
    {
        var live = Appearance(4295164233UL, 4295164283UL) with
        {
            OffhandDyes = new(new DyeColor(0, 1, 0), null),
        };
        var saved = live with
        {
            Mainhand = pinMain ? live.Mainhand : null,
            Offhand = pinOff ? live.Offhand : null,
            MainhandDyes = pinMain ? live.MainhandDyes : default,
            OffhandDyes = pinOff ? live.OffhandDyes : default,
        };
        var config = new Configuration();
        Store(config).PinCurrent([Actor(20, saved)], _ => saved);
        var store = Store(RoundTrip(config));
        var actor = Actor(20, live);
        Assert.True(store.TryGetAppearanceForCurrentJob(actor, out var request));
        var comparison = PinnedOutfitStore.ForPinComparison(live, request);
        Assert.True(PinnedOutfitStore.AppearanceEquals(live, comparison));
        var changedArmor = live with { Equipment = live.Equipment.SetItem(1, 42UL) };
        Assert.False(PinnedOutfitStore.AppearanceEquals(changedArmor, comparison));
        Assert.True(PinnedOutfitStore.CanMaintainWithOutfit(changedArmor, comparison));
        Assert.False(PinnedOutfitStore.CanMaintainWithOutfit(live with { ModelScale = 2 }, comparison));
        Assert.Equal(saved.Mainhand, request.Mainhand);
        Assert.Equal(saved.Offhand, request.Offhand);
        Assert.True(store.TryGetAppearance(actor, out var stored));
        Assert.True(PinnedOutfitStore.AppearanceEquals(saved, stored));

        var changed = live with { Mainhand = 0, Offhand = 0 };
        Assert.Equal(!pinMain && !pinOff, PinnedOutfitStore.CanMaintainWithOutfit(changed,
            PinnedOutfitStore.ForPinComparison(changed, request)));
        var empty = request with { Mainhand = 0 };
        Assert.False(PinnedOutfitStore.CanMaintainWithOutfit(live,
            PinnedOutfitStore.ForPinComparison(live, empty)));
    }

    [Theory]
    [InlineData(Pictomancer, true)]
    [InlineData(Paladin, false)]
    public void FullPinRetainsWeaponsOnlyOnItsRecordedJobAcrossReload(byte currentJob, bool weaponsPinned)
    {
        var saved = Appearance(11, 0);
        var config = new Configuration();
        var store = Store(config);
        var source = Actor(Pictomancer, saved);
        Assert.Equal((1, 0), store.PinCurrent([source], _ => saved));
        Assert.Equal(Pictomancer, Assert.Single(config.PinnedOutfitsByCharacter[1]).WeaponClassJob);

        for (var reload = 0; reload < 2; reload++)
        {
            var current = Appearance(22, 33) with { MainhandDyes = new(new DyeColor(0, 0, 1), null) };
            var target = Actor(currentJob, current);
            Assert.True(store.TryGetAppearanceForCurrentJob(target, out var effective));
            Assert.Equal(weaponsPinned ? saved.Mainhand : current.Mainhand, effective.Mainhand);
            Assert.Equal(weaponsPinned ? saved.Offhand : current.Offhand, effective.Offhand);
            Assert.Equal(weaponsPinned ? saved.MainhandDyes : current.MainhandDyes, effective.MainhandDyes);
            Assert.Equal(weaponsPinned ? saved.OffhandDyes : current.OffhandDyes, effective.OffhandDyes);
            Assert.True(PinnedOutfitStore.AppearanceEquals(saved, effective with
            {
                Mainhand = saved.Mainhand, Offhand = saved.Offhand,
                MainhandDyes = saved.MainhandDyes, OffhandDyes = saved.OffhandDyes,
                PinnedWeaponScope = null,
            }));
            Assert.True(store.TryGetAppearance(target, out var stored));
            Assert.True(PinnedOutfitStore.AppearanceEquals(saved, stored)); // Reads never rewrite saved weapons.
            Assert.True(store.IsPinned(target));
            config = RoundTrip(config);
            store = Store(config);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(Miner)]
    public void LivePinUsesTheSourceJobAtCaptureWhenTheListedJobIsZeroOrStale(byte listedJob)
    {
        var config = new Configuration();
        var listed = Actor(listedJob, Appearance(Pick, 33));
        var live = Appearance(Rod, 0);
        var copy = listed.Current with
        {
            RepresentationKey = new(201, 202, 203, true, 144),
            IsLocalPlayer = false, ClassJob = 0, CurrentAppearance = live,
        };
        var captured = copy.WithLocalWeaponJob(listed.Key.GameObjectId, 12345, Fisher);
        Assert.Equal((1, 0), Store(config).PinCurrent([listed],
            _ => live.WithCapturedWeaponJob(captured.LocalWeaponJob)));
        var pin = Assert.Single(config.PinnedOutfitsByCharacter[1]);
        Assert.Equal(Fisher, pin.WeaponClassJob);
        Assert.Null(pin.Appearance!.CapturedWeaponJob);
        Assert.True(PinnedOutfitStore.AppearanceEquals(live, pin.Appearance));

        var loaded = Store(RoundTrip(config));
        Assert.True(loaded.TryGetAppearanceForCurrentJob(Actor(Fisher, Appearance(11, 12)), out var matching));
        Assert.Equal(Rod, matching.Mainhand);
        Assert.Equal(0UL, matching.Offhand);
        Assert.True(loaded.TryGetAppearanceForCurrentJob(Actor(Miner, Appearance(Pick, 33)), out var other));
        Assert.Equal(Pick, other.Mainhand);
        Assert.Equal(33UL, other.Offhand);
    }

    [Fact]
    public void ReturningToThePinnedJobAndRepinningUseTheCorrectWeapons()
    {
        var config = new Configuration();
        var store = Store(config);
        var saved = Appearance(11, 0);
        store.PinCurrent([Actor(Pictomancer, saved)], _ => saved);
        Assert.True(store.TryGetAppearanceForCurrentJob(Actor(Paladin, Appearance(22, 33)), out var other));
        Assert.Equal(22UL, other.Mainhand);
        Assert.True(store.TryGetAppearanceForCurrentJob(Actor(Pictomancer, Appearance(44, 0)), out var returned));
        Assert.Equal(saved.Mainhand, returned.Mainhand);
        var paladin = Appearance(55, 66);
        store.PinCurrent([Actor(Paladin, paladin)], _ => paladin);
        Assert.Equal(Paladin, Assert.Single(config.PinnedOutfitsByCharacter[1]).WeaponClassJob);
        Assert.True(store.TryGetAppearanceForCurrentJob(Actor(Paladin, Appearance(77, 88)), out var repinned));
        Assert.Equal(paladin.Mainhand, repinned.Mainhand);
        Assert.Equal(paladin.Offhand, repinned.Offhand);
    }

    [Theory]
    [InlineData(Pictomancer)]
    [InlineData(Paladin)]
    public void ExistingPlayerPinsWithoutARecordedJobKeepTheirModelAndArmorButNotWeapons(byte job)
    {
        var saved = Appearance(11, 0);
        var source = Actor(Pictomancer, saved);
        var pin = PinnedOutfitConfiguration.Create(source, saved);
        var json = JObject.FromObject(new Configuration
        {
            PinnedOutfitsByCharacter = new() { [1] = [pin] },
        });
        ((JObject)json["PinnedOutfitsByCharacter"]!["1"]![0]!).Remove("WeaponClassJob");
        var config = json.ToObject<Configuration>()!;
        PinnedOutfitStore.Normalize(config);
        var store = Store(config);
        var current = Appearance(22, 33);
        Assert.True(store.TryGetAppearanceForCurrentJob(Actor(job, current), out var effective));
        Assert.Equal(current.Mainhand, effective.Mainhand);
        Assert.Equal(current.Offhand, effective.Offhand);
        Assert.Equal(saved.ModelCharaId, effective.ModelCharaId);
        Assert.Equal<byte>(saved.Customize, effective.Customize);
        Assert.Equal<ulong>(saved.Equipment, effective.Equipment);
        Assert.Equal(saved.ModelScale, effective.ModelScale);
        Assert.True(PinnedOutfitStore.AppearanceEquals(saved, Assert.Single(config.PinnedOutfitsByCharacter[1]).Appearance!));
        Assert.Null(Assert.Single(config.PinnedOutfitsByCharacter[1]).WeaponClassJob);
    }

    [Fact]
    public void OtherJobEquipmentEditsDoNotReplaceTheWeaponsSavedForThePinnedJob()
    {
        var config = new Configuration();
        var store = Store(config);
        var saved = Appearance(11, 0);
        store.PinCurrent([Actor(Pictomancer, saved)], _ => saved);
        var target = Actor(Paladin, Appearance(22, 33));
        store.UpdateSelectedWeapon(target, false, 55);
        Assert.True(EquipmentCopyData.TryCreate(Appearance(66, 77) with
        { Equipment = Enumerable.Repeat(0x100025UL, 10).ToImmutableArray() }, out var gear));
        store.UpdateEquipment(target, gear);
        Assert.True(store.TryGetAppearance(target, out var stored));
        Assert.Equal(saved.Mainhand, stored.Mainhand);
        Assert.Equal(saved.Offhand, stored.Offhand);
        Assert.Equal(saved.MainhandDyes, stored.MainhandDyes);
        Assert.Equal<ulong>(gear.Equipment, stored.Equipment);
        store.UpdateSelectedWeapon(Actor(Pictomancer, saved), false, 88);
        Assert.True(store.TryGetAppearance(Actor(Pictomancer, saved), out stored));
        Assert.Equal(88UL, stored.Mainhand);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PersistentCreationAndRetainedColorsRespectTheCurrentJob(bool legacy)
    {
        var config = new Configuration();
        var store = Store(config);
        var saved = Appearance(11, 0);
        var source = Actor(Pictomancer, saved);
        store.PinCurrent([source], _ => saved);
        if (legacy) config.PinnedOutfitsByCharacter[1][0].WeaponClassJob = null;
        var state = new ActorAppearancePersistence(() => 1, store.GetWeaponPinScope);
        state.RecordModel(source.Current, saved);
        var current = Appearance(22, 33);
        var paladin = Actor(Paladin, current).Current;
        var create = state.GetCreateAppearance(paladin, 0, out var outfitOnly)!;
        Assert.False(outfitOnly);
        Assert.Null(create.Mainhand);
        Assert.Null(create.Offhand);
        Assert.Equal(default, create.MainhandDyes);
        Assert.Equal(default, create.OffhandDyes);
        Assert.Equal(saved.Equipment, create.Equipment);
        Assert.Equal(saved.Customize, create.Customize);
        var retained = state.GetRetainedAppearance(paladin)!;
        Assert.Equal(current.Mainhand, retained.Mainhand);
        Assert.Equal(current.Offhand, retained.Offhand);
        Assert.Equal(current.MainhandDyes, retained.MainhandDyes);
        Assert.Equal(default, state.GetWeaponDyes(paladin, false, saved.Mainhand));
        var sameJob = state.GetCreateAppearance(source.Current, 0, out _)!;
        Assert.Equal(legacy ? null : saved.Mainhand, sameJob.Mainhand);
        Assert.Equal(legacy ? default : saved.MainhandDyes,
            state.GetWeaponDyes(source.Current, false, saved.Mainhand));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public unsafe void UnpinningBeforeAJobChangeDoesNotBringBackOldWeaponsOnTerritoryChange(bool unpinAll)
    {
        var store = Store(new Configuration());
        var state = new ActorAppearancePersistence(() => 1, store.GetWeaponPinScope);
        var saved = Appearance(11, 0) with
        {
            Equipment = Enumerable.Repeat(0x100025UL, 10).ToImmutableArray(),
            OffhandDyes = new(null, new DyeColor(0, 1, 0)),
            HatVisible = false,
        };
        var whiteMage = Actor(WhiteMage, saved);
        state.RecordOutfit(whiteMage.Current, EquipmentDisplayFormatting.CreateHumanOutfit(saved)!);
        Assert.Equal((1, 0), store.PinCurrent([whiteMage], actor =>
        {
            state.RecordPinAppearance(actor.Current, saved);
            return saved;
        }));
        if (unpinAll)
            Assert.Equal(1, store.UnpinAll());
        else
            Assert.True(store.Unpin(whiteMage));
        Assert.False(store.IsPinned(whiteMage));
        Assert.Equal(saved.Mainhand, state.GetCreateAppearance(whiteMage.Current, 0, out _)!.Mainhand);
        Assert.False(state.HasLocalModelSearchAppearance(whiteMage.Key));

        var gameWeapons = Appearance(22, 33);
        var original = Actor(Pictomancer, gameWeapons).Current;
        var movedKey = original.LogicalKey with { OriginalObjectIndex = 4, TerritoryId = 145, Lifetime = 2 };
        var moved = original with
        {
            LogicalKey = state.Resolve(original.ContinuityKey!.Value, movedKey),
            RepresentationKey = original.RepresentationKey with { ObjectIndex = 4, TerritoryId = 145 },
        };
        Assert.Equal(whiteMage.Key, moved.LogicalKey);
        var create = state.GetCreateAppearance(moved, 0, out var outfitOnly)!;
        Assert.False(outfitOnly);
        Assert.Null(create.Mainhand);
        Assert.Null(create.Offhand);
        Assert.Equal(default, create.MainhandDyes);
        Assert.Equal(default, create.OffhandDyes);
        Assert.Equal(default, state.GetWeaponDyes(moved, false, saved.Mainhand));
        Assert.Equal(default, state.GetWeaponDyes(moved, true, saved.Offhand));
        Assert.Equal(saved.Equipment, create.Equipment);
        Assert.Equal(saved.Customize, create.Customize);
        Assert.False(create.HatVisible);

        Character native = default;
        native.CharacterData.ClassJob = Pictomancer;
        native.DrawData.Weapon(DrawDataContainer.WeaponSlot.MainHand).ModelId.Value = 22;
        native.DrawData.Weapon(DrawDataContainer.WeaponSlot.OffHand).ModelId.Value = 33;
        NativeDrawObjectInjector.SubstituteBacking(&native, create);
        Assert.Equal(22UL, native.DrawData.Weapon(DrawDataContainer.WeaponSlot.MainHand).ModelId.Value);
        Assert.Equal(33UL, native.DrawData.Weapon(DrawDataContainer.WeaponSlot.OffHand).ModelId.Value);
    }

    [Theory]
    [InlineData(WhiteMage)]
    [InlineData(Pictomancer)]
    public void AReappliedPinDoesNotRetainTheOtherJobsWeaponsAfterUnpinning(byte jobDuringReapply)
    {
        var store = Store(new Configuration());
        var saved = Appearance(11, 0);
        store.PinCurrent([Actor(WhiteMage, saved)], _ => saved);
        var current = Actor(jobDuringReapply, Appearance(22, 33));
        Assert.True(store.TryGetAppearanceForCurrentJob(current, out var reapplied));
        var state = new ActorAppearancePersistence(() => 1, store.GetWeaponPinScope);
        state.RecordModel(current.Current, reapplied);
        Assert.True(store.Unpin(current));

        var other = state.GetCreateAppearance(Actor(Paladin, Appearance(55, 66)).Current, 0, out _)!;
        Assert.Null(other.Mainhand);
        Assert.Null(other.Offhand);
        Assert.Equal(saved.Equipment, other.Equipment);
        var original = state.GetCreateAppearance(Actor(WhiteMage, saved).Current, 0, out _)!;
        Assert.Equal(jobDuringReapply == WhiteMage ? saved.Mainhand : null, original.Mainhand);
        Assert.Equal(jobDuringReapply == WhiteMage ? saved.Offhand : null, original.Offhand);
    }

    [Fact]
    public void ArmorEditsKeepTheCapturedWeaponJobsAndAWeaponEditOnlyChangesItsOwnHand()
    {
        var state = new ActorAppearancePersistence();
        var saved = Appearance(11, 12);
        var whiteMage = Actor(WhiteMage, saved).Current;
        var pictomancer = Actor(Pictomancer, Appearance(22, 33)).Current;
        state.RecordPinAppearance(whiteMage, saved);

        var armor = EquipmentDisplayFormatting.CreateHumanOutfit(saved with
        {
            Equipment = Enumerable.Repeat(0x100025UL, 10).ToImmutableArray(),
        })!;
        Plugin.RecordEquipmentCopy(state, pictomancer, EquipmentCopyData.FromOutfit(armor), null);
        Assert.Null(state.GetCreateAppearance(pictomancer, 0, out _)!.Mainhand);
        Assert.Equal(saved.Mainhand, state.GetCreateAppearance(whiteMage, 0, out _)!.Mainhand);

        state.RecordWeapon(pictomancer, false, 44);
        var differentJob = state.GetCreateAppearance(pictomancer, 0, out _)!;
        Assert.Equal(44UL, differentJob.Mainhand);
        Assert.Null(differentJob.Offhand);
        Assert.Equal(0x100025UL, differentJob.Equipment[0]);
        var originalJob = state.GetCreateAppearance(whiteMage, 0, out _)!;
        Assert.Null(originalJob.Mainhand);
        Assert.Equal(saved.Offhand, originalJob.Offhand);
    }

    [Fact]
    public void CapturingACustomizeEditUsesTheCurrentlyEquippedWeaponsAfterUnpinning()
    {
        var store = Store(new Configuration());
        var state = new ActorAppearancePersistence(() => 1, store.GetWeaponPinScope);
        var saved = Appearance(11, 0);
        var whiteMage = Actor(WhiteMage, saved);
        store.PinCurrent([whiteMage], actor =>
        {
            state.RecordPinAppearance(actor.Current, saved);
            return saved;
        });
        Assert.True(store.Unpin(whiteMage));
        var changed = Appearance(44, 0) with { Customize = saved.Customize.SetItem(3, 50) };
        state.RecordModel(Actor(WhiteMage, changed).Current, changed);

        var same = state.GetCreateAppearance(whiteMage.Current, 0, out _)!;
        Assert.Equal(44UL, same.Mainhand);
        Assert.Equal(changed.Customize, same.Customize);
        var other = state.GetCreateAppearance(Actor(Pictomancer, Appearance(22, 33)).Current, 0, out _)!;
        Assert.Null(other.Mainhand);
        Assert.Null(other.Offhand);
        Assert.Equal(changed.Customize, other.Customize);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public unsafe void QueuedPinUsesSavedWeaponsOnlyIfTheExecutionJobMatches(bool returnToPinnedJob)
    {
        var config = new Configuration();
        var store = Store(config);
        var saved = Appearance(11, 0);
        var source = Actor(Pictomancer, saved);
        store.PinCurrent([source], _ => saved);
        var queueTarget = returnToPinnedJob
            ? Actor(Paladin, Appearance(22, 33) with { ModelCharaId = 999 }) : source;
        Assert.True(store.TryGetAppearanceForCurrentJob(queueTarget, out var queued));
        if (returnToPinnedJob)
        {
            Assert.Equal(22UL, queued.Mainhand);
            Assert.False(PinnedOutfitStore.CanMaintainWithOutfit(queueTarget.Current.CurrentAppearance!, queued));
        }
        Character character = default;
        character.CharacterData.ClassJob = returnToPinnedJob ? Pictomancer : Paladin;
        character.DrawData.Weapon(DrawDataContainer.WeaponSlot.MainHand).ModelId.Value = 22;
        character.DrawData.Weapon(DrawDataContainer.WeaponSlot.OffHand).ModelId.Value = 33;
        var effective = queued.ForWeaponJob(character.CharacterData.ClassJob);
        NativeDrawObjectInjector.SubstituteBacking(&character, effective);
        Assert.Equal(returnToPinnedJob ? saved.Mainhand!.Value : 22UL,
            character.DrawData.Weapon(DrawDataContainer.WeaponSlot.MainHand).ModelId.Value);
        Assert.Equal(returnToPinnedJob ? saved.Offhand!.Value : 33UL,
            character.DrawData.Weapon(DrawDataContainer.WeaponSlot.OffHand).ModelId.Value);
        Assert.Equal(returnToPinnedJob ? saved.MainhandDyes : default, effective.MainhandDyes);
        Assert.Equal(returnToPinnedJob ? saved.OffhandDyes : default, effective.OffhandDyes);
        Assert.Equal(saved.ModelCharaId, effective.ModelCharaId);
        Assert.Equal(saved.Equipment, effective.Equipment);
        if (!returnToPinnedJob)
        {
            Assert.Null(effective.Mainhand);
            Assert.Null(effective.Offhand);
        }
    }

    [Fact]
    public void JobScopeDoesNotRestrictNpcPinsOrAnotherPlayersUnpinnedAppearance()
    {
        var config = new Configuration();
        var store = Store(config);
        var saved = Appearance(11, 0);
        var npc = Actor(Pictomancer, saved, ObjectKind.EventNpc);
        store.PinCurrent([npc], _ => saved);
        Assert.True(store.TryGetAppearanceForCurrentJob(Actor(Paladin, Appearance(22, 33), ObjectKind.EventNpc), out var effective));
        Assert.Same(saved, effective);
        var state = new ActorAppearancePersistence(() => 1, store.GetWeaponPinScope);
        var player = (Actor(Pictomancer, saved).Current with { IsLocalPlayer = false })
            .WithLocalWeaponJob(555, 666, Paladin);
        Assert.False(player.IsLocalPlayer);
        Assert.Equal(Pictomancer, player.ClassJob);
        state.RecordModel(player, saved);
        var changed = player with { ClassJob = Paladin, CurrentAppearance = Appearance(22, 33) };
        Assert.Equal(saved.Mainhand, state.GetCreateAppearance(changed, 0, out _)!.Mainhand);
        Assert.Equal(saved.MainhandDyes, state.GetWeaponDyes(changed, false, saved.Mainhand));
    }

    [Theory]
    [InlineData(false, false, 11, true)]
    [InlineData(true, false, 11, true)]
    [InlineData(false, true, 12, false)]
    [InlineData(true, true, 12, false)]
    [InlineData(false, false, 99, true)]
    [InlineData(true, true, 99, true)]
    public void AMatchingPinSuppliesItsOwnDrawColorWithoutMaskingTheComparison(
        bool hasModel, bool offhand, int otherModel, bool dyed)
    {
        var store = Store(new Configuration());
        var state = new ActorAppearancePersistence(() => 1, store.GetWeaponPinScope);
        var red = new WeaponDyes(null, new(1, 0, 0));
        var saved = Appearance(11, 12) with
        {
            MainhandDyes = offhand ? default : red,
            OffhandDyes = offhand ? red : default,
        };
        var original = Actor(Pictomancer, saved);
        var changed = Actor(Paladin, saved);
        if (hasModel) state.RecordModel(original.Current, saved);
        Assert.Equal((1, 0), store.PinCurrent([original], _ => saved));
        var otherDyes = dyed ? new WeaponDyes(new(0, 0, 1), null) : default;
        state.RecordWeapon(changed.Current, offhand, (ulong)otherModel, otherDyes);

        var create = state.GetCreateAppearance(original.Current, 0, out _)!;
        Assert.Equal(saved.Mainhand, create.Mainhand);
        Assert.Equal(saved.MainhandDyes, create.MainhandDyes);
        Assert.Equal(saved.Offhand, create.Offhand);
        Assert.Equal(saved.OffhandDyes, create.OffhandDyes);
        var rendered = (offhand ? 12UL : 11UL) | (7UL << 48);
        Assert.Equal(default, state.GetWeaponDyes(original.Current, offhand, rendered));
        Assert.Equal(default, state.GetWeaponDyes(changed.Current, offhand, (ulong)otherModel));
        Assert.Equal(red, state.GetDrawWeaponDyes(original.Current, offhand, rendered));
        Assert.Equal(default, state.GetDrawWeaponDyes(original.Current, offhand, 77));
        Assert.Equal(default, state.GetDrawWeaponDyes(original.Current, offhand, 0));
        Assert.Equal(default, state.GetDrawWeaponDyes(original.Current, offhand, null));
        Assert.Equal(default, state.GetDrawWeaponDyes(changed.Current, offhand, rendered));

        Assert.True(store.Unpin(original));
        var unpinned = state.GetCreateAppearance(original.Current, 0, out _)!;
        Assert.Null(offhand ? unpinned.Offhand : unpinned.Mainhand);
        Assert.Equal(default, state.GetWeaponDyes(original.Current, offhand, rendered));
        Assert.Equal(default, state.GetDrawWeaponDyes(original.Current, offhand, rendered));
        Assert.Equal(otherDyes, state.GetWeaponDyes(changed.Current, offhand, (ulong)otherModel));
    }

    [Theory]
    [InlineData("legacy")]
    [InlineData("unspecified")]
    [InlineData("removed")]
    [InlineData("other-player")]
    public void AStoredColorCannotSupplyANonmatchingOrUnspecifiedWeapon(string scenario)
    {
        var config = new Configuration();
        var store = Store(config);
        var state = new ActorAppearancePersistence(() => 1, store.GetWeaponPinScope);
        var saved = Appearance(11, 12) with
        {
            Mainhand = scenario switch { "unspecified" => null, "removed" => 0UL, _ => 11UL },
        };
        var actor = Actor(Pictomancer, saved).Current with { IsLocalPlayer = scenario != "other-player" };
        var entry = new ActorEntry(actor.LogicalKey, actor.Name, actor.ObjectKind, actor.IsLocalPlayer, [actor]);
        state.RecordPinAppearance(actor, saved);
        Assert.Equal((1, 0), store.PinCurrent([entry], _ => saved));
        if (scenario == "legacy") config.PinnedOutfitsByCharacter[1][0].WeaponClassJob = null;
        var blue = new WeaponDyes(new(0, 0, 1), null);
        state.RecordWeapon(actor with { ClassJob = Paladin }, false, 11, blue);
        var expected = scenario == "other-player" ? blue : default;
        Assert.Equal(expected, state.GetWeaponDyes(actor, false, 11));
        Assert.Equal(expected, state.GetDrawWeaponDyes(actor, false, 11));
        Assert.Equal(default, state.GetDrawWeaponDyes(actor, false, 0));
    }

    [Fact]
    public void ExplicitWeaponRequestTakesPrecedenceOverThePinnedDrawColorOnlyDuringItsTransaction()
    {
        var store = Store(new Configuration());
        var state = new ActorAppearancePersistence(() => 1, store.GetWeaponPinScope);
        var saved = Appearance(11, 12);
        var actor = Actor(Pictomancer, saved);
        Assert.Equal((1, 0), store.PinCurrent([actor], _ => saved));
        state.RecordWeapon(actor.Current with { ClassJob = Paladin }, false, 11, new WeaponDyes(new(0, 0, 1), null));
        using var consumer = new OneShotAppearanceConsumerTransaction
        {
            GetWeaponDyes = (_, offhand, weapon) => state.GetDrawWeaponDyes(actor.Current, offhand, weapon),
        };
        var representation = actor.Current.RepresentationKey;
        var owner = (nint)0x14000;
        var request = saved with { MainhandDyes = new(new(0, 1, 0), null) };
        var active = consumer.Begin(Guid.NewGuid(), representation, representation.ObjectIndex, owner, request);
        Assert.Equal(request.MainhandDyes, consumer.ResolveWeaponDyes(owner, representation.ObjectIndex, 0, 11));
        consumer.Abort(active);
        Assert.Equal(saved.MainhandDyes, consumer.ResolveWeaponDyes(owner, representation.ObjectIndex, 0, 11));
        Assert.Equal(default, state.GetWeaponDyes(actor.Current, false, 11));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OtherJobAndLegacyPinsCompareUsingTheGPoseCopiesOwnWeaponColors(bool legacy)
    {
        var config = new Configuration();
        var store = Store(config);
        var saved = Appearance(11, 12);
        var original = Actor(Pictomancer, saved);
        Assert.Equal((1, 0), store.PinCurrent([original], _ => saved));
        if (legacy) config.PinnedOutfitsByCharacter[1][0].WeaponClassJob = null;
        var field = Actor(legacy ? Pictomancer : Paladin, Appearance(22, 33));
        var rendered = field.Current.CurrentAppearance! with
        {
            MainhandDyes = new(null, new(0, 1, 0)),
            OffhandDyes = new(new(0, 0, 1), null),
        };
        var copy = field.Current with
        {
            RepresentationKey = new(201, 202, 203, true, 144),
            IsLocalPlayer = false, ClassJob = 0, CurrentAppearance = rendered,
        };
        Assert.True(store.TryGetAppearanceForCurrentJob(field, out var queued));
        var resolved = copy.WithLocalWeaponJob(legacy ? 999UL : field.Key.GameObjectId, 12345, field.Current.ClassJob);
        Assert.False(resolved.IsLocalPlayer);
        Assert.Equal(field.Current.ClassJob, resolved.LocalWeaponJob);
        Assert.Equal(field.Current.ClassJob, resolved.ClassJob);
        var request = queued.ForWeaponJob(resolved.ClassJob);
        Assert.Null(request.Mainhand);
        Assert.Null(request.Offhand);
        Assert.Equal(default, request.MainhandDyes);
        Assert.Equal(default, request.OffhandDyes);
        var comparison = PinnedOutfitStore.ForPinComparison(rendered, request);
        Assert.True(PinnedOutfitStore.AppearanceEquals(rendered, comparison));
        Assert.True(store.TryGetAppearance(original, out var unchanged));
        Assert.True(PinnedOutfitStore.AppearanceEquals(saved, unchanged));
    }

    [Fact]
    public void RuntimeRequestScopeIsNotSerializedAsAnotherSourceOfPinSettings()
    {
        var saved = Appearance(11, 0);
        var appearance = saved with
        { PinnedWeaponScope = new(Pictomancer, new(saved.Mainhand, saved.Offhand, saved.MainhandDyes, saved.OffhandDyes)) };
        Assert.DoesNotContain("PinnedWeaponScope", JsonConvert.SerializeObject(appearance));
        var state = new ActorAppearancePersistence();
        state.RecordModel(Actor(Pictomancer, appearance).Current, appearance);
        Assert.Null(state.GetModel(Actor(Pictomancer, appearance).Key)!.PinnedWeaponScope);
    }

    private static PinnedOutfitStore Store(Configuration config) => new(config, () => { }, () => 1);

    private static Configuration RoundTrip(Configuration config)
    {
        var loaded = JsonConvert.DeserializeObject<Configuration>(JsonConvert.SerializeObject(config))!;
        PinnedOutfitStore.Normalize(loaded);
        return loaded;
    }

    private static ActorEntry Actor(byte job, AppearanceData appearance, ObjectKind kind = ObjectKind.Pc)
    {
        var key = new LogicalActorKey(0, 101, 102, kind == ObjectKind.Pc ? 0U : 100U, kind, 144)
        { Continuity = new(kind, 1, 12345, 0, 0) };
        var snapshot = new ActorSnapshot(key, new(0, 101, 102, false, 144), "Test Actor", kind, key.BaseId,
            0, 1, 1, 1, job, 100, kind == ObjectKind.Pc, CurrentAppearance: appearance)
        { ContinuityKey = key.Continuity };
        return new(key, snapshot.Name, kind, snapshot.IsLocalPlayer, [snapshot]);
    }

    private static AppearanceData Appearance(ulong mainhand, ulong offhand)
        => AppearanceData.Create(0, ModelCategory.Human, 0, AppearanceCompleteness.Complete,
            Enumerable.Repeat((byte)1, 26), Enumerable.Repeat(0x100012UL, 10),
            mainhand: mainhand, offhand: offhand, visorToggled: false, facewearModelId: 0, hatVisible: true)
        with { MainhandDyes = new(new DyeColor(1, 0, 0), null) };
}
