using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;
using ActorMorpher.Actors;
using ActorMorpher.Appearance;
using ActorMorpher.BulkOutfit;
using ActorMorpher.Customization;
using Dalamud.Game.ClientState.Objects.Enums;
using Newtonsoft.Json;
using Xunit;
using static ActorMorpher.Appearance.CustomizeColorOverride;

namespace ActorMorpher.Tests;

public sealed class AuRaScaleEditorTests
{
    private static ActorSnapshot AuRa()
    {
        var draft = Draft();
        var appearance = AppearanceData.Create(0, ModelCategory.Human, 0, AppearanceCompleteness.Complete,
            draft.ToCustomize(), Enumerable.Repeat(10UL, 10), 1, 11, 12, false, 0, true);
        return new(draft.Actor, draft.Representation, "Actor", ObjectKind.Pc, 0, 0, 6, 0, 1, 19, 90, true,
            CurrentAppearance: appearance);
    }

    [Fact]
    public void ScaleOnlyPublicationFollowsLiveGearAcrossGPoseAndReleasesTheLastEdit()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        static void Set(object target, string name, object value)
            => target.GetType().GetField(name, flags)!.SetValue(target, value);
        var actor = AuRa();
        var original = actor.CurrentAppearance!;
        var entry = new ActorEntry(actor.LogicalKey, actor.Name, actor.ObjectKind, true, [actor]);
        var state = new ActorAppearancePersistence();
        var pins = new PinnedOutfitStore(new Configuration(), () => { }, () => 1);
        var registry = (ActorRegistry)RuntimeHelpers.GetUninitializedObject(typeof(ActorRegistry));
        Set(registry, "syncRoot", new object());
        Set(registry, "entries", new[] { entry });
        Set(registry, "persistence", state);
        var plugin = (Plugin)RuntimeHelpers.GetUninitializedObject(typeof(Plugin));
        Set(plugin, "actorRegistry", registry);
        Set(plugin, "appearancePersistence", state);
        Set(plugin, "pinnedOutfitStore", pins);
        // No draw injector is installed. A scale-only edit must not enable model injection.
        void Publish(AppearanceData appearance)
            => Assert.True((bool)typeof(Plugin).GetMethod("PublishAppliedAppearance", flags)!
                .Invoke(plugin, [registry.Entries.Single().Current, appearance, true, null, true])!);

        var scale = new CustomizeColorOverride(Scales, 1, 0, 0);
        Publish(original with { CustomizeColors = [scale] });
        Assert.True(registry.Entries.Single().Current.IsAppearanceManaged);
        Assert.False(registry.Entries.Single().Current.IsModelManaged);
        Assert.Null(state.GetModel(actor.LogicalKey));
        Assert.Null(state.GetCreateAppearance(actor.LogicalKey, 0, out _));
        var live = original with { Equipment = original.Equipment.SetItem(1, 55), Mainhand = 88, HatVisible = false };
        var pose = actor with { CurrentAppearance = live,
            RepresentationKey = actor.RepresentationKey with { IsGPoseRepresentation = true } };
        var updated = ActorRegistry.RetainManagedAppearance(pose,
            new Dictionary<(LogicalActorKey, ActorRepresentationKey), AppearanceData>(), state.GetRetainedAppearance, state);
        Assert.True(updated.IsAppearanceManaged);
        Assert.False(updated.IsModelManaged);
        Assert.Equal(live, updated.CurrentAppearance! with { CustomizeColors = live.CustomizeColors });
        Assert.True(CustomizeCopyData.TryCreate(updated.CurrentAppearance, out var copied));
        Assert.Equal(scale, Assert.Single(copied.CustomizeColors));
        Assert.Equal((1, 0), Plugin.PinModifiedActors(pins, state, [], _ => false, _ => null));
        Assert.True(pins.TryGetAppearance(entry, out var saved));
        Assert.Equal(scale, Assert.Single(saved.CustomizeColors));
        Publish(live);
        Assert.True(pins.TryGetAppearance(entry, out var cleared));
        Assert.Empty(cleared.CustomizeColors);
        Assert.Equal(saved.Equipment, cleared.Equipment);
        Assert.Equal(saved.Mainhand, cleared.Mainhand);
        Assert.False(registry.Entries.Single().Current.IsAppearanceManaged);
        Assert.False(registry.Entries.Single().Current.OnlyScaleColorsManaged);
        Assert.Null(state.GetScaleAppearance(pose));
        Assert.Empty(state.GetAbsentModifiedActors([], []));
        Assert.Null(state.GetCreateAppearance(actor.LogicalKey, 0, out _));
    }

    [Fact]
    public void EquipmentAndScaleRestoresPreserveEachOthersPartialEdits()
    {
        var state = new ActorAppearancePersistence();
        var actor = AuRa();
        var original = actor.CurrentAppearance!;
        var tinted = original with { CustomizeColors = [new(ScaleHighlight, 0, 1, 0)] };
        state.RecordWeapon(actor, false, 987);
        state.RecordScaleColors(actor, tinted);
        state.RecordScaleColors(actor, original);
        var partial = state.GetCreateAppearance(actor.LogicalKey, 0, out var outfitOnly)!;
        Assert.True(outfitOnly);
        Assert.Equal(987UL, partial.Mainhand);
        Assert.Empty(partial.Equipment);
        state.RecordScaleColors(actor, tinted);
        Assert.True(EquipmentCopyData.TryCreate(original, out var equipment));
        state.RestoreEquipment(actor, equipment);
        Assert.Null(state.GetCreateAppearance(actor.LogicalKey, 0, out _));
        Assert.Equal<CustomizeColorOverride>(tinted.CustomizeColors, state.GetScaleAppearance(actor)!.CustomizeColors);
        state.Restore(actor.LogicalKey);
        Assert.Null(state.GetScaleAppearance(actor));
    }

    [Fact]
    public void ScaleEditsDoNotReplaceAnExistingModelOrItsWeaponJob()
    {
        var state = new ActorAppearancePersistence();
        var actor = AuRa();
        var original = actor.CurrentAppearance!;
        var retained = original with { Mainhand = 123, ModelScale = 1.3f, ExtendedBust = 142,
            CustomizeColors = [new(8, 0, 1, 0)] };
        state.RecordModel(actor, retained, actor.ClassJob);
        var scales = new CustomizeColorOverride(Scales, 0, 0, 1);
        state.RecordScaleColors(actor, original with { CustomizeColors = [scales] });
        var result = state.GetModel(actor.LogicalKey)!;
        Assert.Equal<CustomizeColorOverride>([retained.CustomizeColors[0], scales], result.CustomizeColors);
        Assert.Equal(retained, result with { CustomizeColors = retained.CustomizeColors });
        Assert.True(state.HasLocalModelSearchAppearance(actor.LogicalKey));
        Assert.Equal(original.Mainhand, state.GetRetainedAppearance(actor with { ClassJob = 20 })!.Mainhand);
        state.RecordScaleColors(actor, original);
        Assert.Equal<CustomizeColorOverride>(retained.CustomizeColors, state.GetModel(actor.LogicalKey)!.CustomizeColors);
    }

    private static CustomizeEditState Draft()
    {
        var key = new LogicalActorKey(1, 1, 1, 0, ObjectKind.Pc, 30) { Lifetime = 1 };
        var actor = new ActorSnapshot(key, new(1, 1, 1, false, 30), "Actor", ObjectKind.Pc, 0, 0, 1, 0, 1, 19, 90, true);
        return new(actor, new byte[26].ToImmutableArray().SetItem(0, 6));
    }

    [Fact]
    public void HighlightToggleKeepsTheBaseAndRemembersBlackOnlyInTheCurrentEdit()
    {
        var draft = Draft();
        draft.ChooseFreeColor(Scales, Vector3.UnitY);
        draft.BeginFieldChanges();
        draft.SetScaleHighlight(true);
        Assert.Equal(Vector3.One, draft.GetColor(ScaleHighlight));
        draft.ChooseFreeColor(ScaleHighlight, Vector3.Zero);
        draft.BeginFieldChanges();
        draft.SetScaleHighlight(false);
        Assert.Equal(1u << ScaleHighlight, draft.ColorChangeMask);
        Assert.Equal(Scales, Assert.Single(draft.ToColorOverrides()).Index);
        Assert.Equal(Vector3.UnitY, draft.GetColor(Scales));
        draft.SetScaleHighlight(true);
        Assert.Equal(Vector3.Zero, draft.GetColor(ScaleHighlight));
        Assert.Equal<byte>(draft.Original, draft.ToCustomize());
        Assert.All(draft.GetFieldChangeMasks(), value => Assert.Equal((byte)0, value));
        draft.ResetScaleColors();
        draft.SetScaleHighlight(true);
        Assert.Equal(Vector3.One, draft.GetColor(ScaleHighlight));
    }

    [Fact]
    public void OldTailColorsDoNotBecomeHighlightsOrChangeTheSharedBase()
    {
        var original = AuRa();
        var saved = JsonConvert.DeserializeObject<CustomizeColorOverride>(
            """{"Index":27,"R":0,"G":1,"B":0,"DefaultTail":true}""");
        var draft = new CustomizeEditState(original, original.CurrentAppearance!.Customize,
            [new(Scales, 1, 0, 0), saved]);
        Assert.Equal(Scales, Assert.Single(draft.ToColorOverrides()).Index);
        Assert.Equal(Vector3.UnitX, draft.GetColor(Scales));
        Assert.Null(draft.GetColor(ScaleHighlight));
        var pinned = original.CurrentAppearance with
        {
            CustomizeColors = [new(8, 0, 1, 1), new(Scales, 1, 0, 0), saved]
        };
        draft.BeginFieldChanges();
        draft.ResetScaleColors();
        var clear = new CustomizeLiveRequest(Guid.NewGuid(), draft.Actor, draft.Representation,
            draft.ToCustomize(), draft.ToColorOverrides(), draft.GetFieldChangeMasks(), draft.ColorChangeMask);
        Assert.True(clear.ChangesOnlyScales);
        Assert.Equal(8, Assert.Single(clear.CreateAppearance(pinned).CustomizeColors).Index);
        var unrelated = clear with { ColorMask = 1u << 8 };
        Assert.Contains(saved, unrelated.CreateAppearance(pinned).CustomizeColors);
        draft.SetScaleHighlight(true);
        Assert.Equal(Vector3.One, draft.GetColor(ScaleHighlight));
    }

    [Fact]
    public void HighlightOnlyAndScaleResetLeaveOtherCustomizationUntouched()
    {
        var draft = Draft();
        draft.ChooseFreeColor(8, Vector3.UnitX);
        draft.SetScaleHighlight(true);
        draft.ChooseFreeColor(ScaleHighlight, Vector3.UnitZ);
        Assert.Null(draft.GetColor(Scales));
        draft.ChooseFreeColor(Scales, Vector3.UnitY);
        draft.BeginFieldChanges();
        draft.ResetScaleColors();
        Assert.Equal((1u << Scales) | (1u << ScaleHighlight), draft.ColorChangeMask);
        Assert.Equal(8, Assert.Single(draft.ToColorOverrides()).Index);
        Assert.False(draft.HasColorOverride(ScaleHighlight));
        Assert.Equal<byte>(draft.Original, draft.ToCustomize());
    }

    [Fact]
    public void LeavingAuRaClearsScaleOverridesAndRestoresTheCorrectModeOnPasteOrReset()
    {
        var draft = Draft();
        draft.ChooseFreeColor(Scales, Vector3.UnitY);
        draft.SetScaleHighlight(true);
        draft.ChooseFreeColor(ScaleHighlight, Vector3.UnitZ);
        var copy = new CustomizeCopyData(draft.ToCustomize(), draft.ToColorOverrides());
        draft.BeginFieldChanges();
        draft.SetValue(0, 1);
        Assert.False(draft.IsAuRa);
        Assert.Equal((1u << Scales) | (1u << ScaleHighlight), draft.ColorChangeMask);
        Assert.Empty(draft.ToColorOverrides());
        draft.Paste(copy);
        Assert.True(draft.IsAuRa);
        Assert.True(draft.HasColorOverride(ScaleHighlight));
        Assert.Equal(Vector3.UnitZ, draft.GetColor(ScaleHighlight));
        draft.Reset();
        Assert.False(draft.HasColorOverride(ScaleHighlight));
        Assert.Empty(draft.ToColorOverrides());
    }
}
