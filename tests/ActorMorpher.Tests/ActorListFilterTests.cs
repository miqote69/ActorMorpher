using System.Linq;
using ActorMorpher.Actors;
using ActorMorpher.Appearance;
using ActorMorpher.Interop;
using Dalamud.Game;
using Dalamud.Game.ClientState.Objects.Enums;
using Xunit;

namespace ActorMorpher.Tests;

public sealed class ActorListFilterTests
{
    [Fact]
    public void SameNameAndYoungAppearanceDoNotChangeLogicalPlayerOrNpcType()
    {
        var local = Actor(1, ObjectKind.Pc, local: true);
        var playerCopy = Actor(2, ObjectKind.Pc, copyKind: ObjectKind.EventNpc);
        var youngCopy = Actor(3, ObjectKind.EventNpc, copyKind: ObjectKind.Pc);
        var adult = Actor(4, ObjectKind.EventNpc, age: NpcAge.Normal);
        var old = Actor(5, ObjectKind.BattleNpc, age: NpcAge.Old);
        var companion = Actor(6, ObjectKind.Companion);
        ActorEntry[] source = [local, playerCopy, youngCopy, adult, old, companion];

        Assert.Equal(source, Filter(source));
        Assert.Equal(new[] { local, playerCopy }, Filter(source, type: 1));
        Assert.Equal(new[] { youngCopy, adult, old, companion }, Filter(source, type: 2));
        Assert.Equal(new[] { youngCopy, companion }, Filter(source, type: 3));
    }

    [Fact]
    public void AgeRaceAndGenderFollowTheResolvedRepresentationAcrossGPoseChanges()
    {
        var field = Actor(1, age: NpcAge.Normal);
        var copy = field.Current.WithVisibleHumanCustomize(8, 1, (byte)NpcAge.Young) with
        {
            RepresentationKey = new(201, 201, 201, true),
            CurrentAppearance = AppearanceData.Create(0, ModelCategory.Human, 0,
                AppearanceCompleteness.Complete, [8, 1, 4], []),
        };
        var mapped = field with { Representations = [field.Current, copy] };
        ActorEntry[] source = [mapped, Actor(2, age: NpcAge.Normal)];

        Assert.Empty(Filter(source, type: 3));
        Assert.Same(mapped, Assert.Single(Filter(source, gpose: true)));
        Assert.Same(mapped, Assert.Single(Filter(source, type: 3, race: 8, gender: 2, gpose: true)));
        Assert.Empty(Filter(source, race: 1, gpose: true));
        Assert.Empty(Filter(source, gender: 1, gpose: true));
        Assert.Equal(source, Filter(source, race: 1, gender: 1));
    }

    [Fact]
    public void UnknownAndNonHumanNpcDoNotMatchStaleHumanAttributes()
    {
        var npc = Actor(1);
        var monster = npc.Current with
        {
            CurrentAppearance = AppearanceData.Create(99, ModelCategory.Monster, 0,
                AppearanceCompleteness.ModelOnly, [], []),
        };
        ActorEntry[] source = [npc with { Representations = [monster] }, Actor(2, age: null, race: null, gender: null)];

        Assert.Equal(source, Filter(source, type: 2));
        Assert.Empty(Filter(source, type: 3));
        Assert.Empty(Filter(source, race: 1));
        Assert.Empty(Filter(source, gender: 1));
    }

    [Fact]
    public void EachRaceChoiceSelectsItsOwnRace()
    {
        var source = Enumerable.Range(1, 8).Select(i => Actor((ushort)i, race: (byte)i)).ToArray();
        for (var race = 1; race <= 8; ++race)
            Assert.Same(source[race - 1], Assert.Single(Filter(source, race: race)));
    }

    [Fact]
    public void PinnedTakesPrecedenceOverModifiedAndUnpinningUpdatesTheSameList()
    {
        var untouched = Actor(1);
        var changed = Actor(2);
        var pinOnly = Actor(3);
        var both = Actor(4);
        ActorEntry[] source = [untouched, changed, pinOnly, both];
        ActorEntry[] pins = [pinOnly, both];
        ActorEntry[] ByState(int state) => Filter(source, state: state, pinned: pins, modified: [changed, both]);

        Assert.Same(untouched, Assert.Single(ByState(1)));
        Assert.Same(changed, Assert.Single(ByState(2)));
        Assert.Equal(pins, ByState(3));
        pins = [];
        Assert.Empty(ByState(3));
        Assert.Equal(new[] { changed, both }, ByState(2));
        Assert.Equal(source, ByState(0));
    }

    [Fact]
    public void JapaneseNameAndAllChoicesIntersectAndCanBeCleared()
    {
        var match = Actor(1);
        var otherName = Actor(2, name: "エリー");
        var player = Actor(3, ObjectKind.Pc);
        var unpinned = Actor(4);
        var otherRace = Actor(5, race: 2);
        var otherGender = Actor(6, gender: 1);
        ActorEntry[] source = [match, otherName, player, unpinned, otherRace, otherGender];
        ActorEntry[] pins = [match, otherName, player, otherRace, otherGender];

        Assert.Same(match, Assert.Single(Filter(source, "りｽ", 3, 3, 1, 1, pinned: pins)));
        Assert.Empty(Filter(source, "りｽ", 3, 3, 2, 2, pinned: pins));
        Assert.Equal(new[] { match, unpinned }, Filter(source, "りｽ", 3, 0, 1, 1, pinned: pins));
        Assert.Equal(source, Filter(source, " ", pinned: pins));
    }

    private static ActorEntry[] Filter(ActorEntry[] source, string name = "", int type = 0, int state = 0,
        int race = 0, int gender = 0, bool gpose = false, ActorEntry[]? pinned = null, ActorEntry[]? modified = null)
        => MainWindow.FilterActors(source, name, type, state, race, gender, ClientLanguage.Japanese,
            key => pinned?.Any(actor => actor.Key == key) == true,
            key => modified?.Any(actor => actor.Key == key) == true,
            key => RegistryActorResolver.SelectRepresentation(source.Single(actor => actor.Key == key), gpose));

    private static ActorEntry Actor(ushort id, ObjectKind kind = ObjectKind.EventNpc, string name = "アリス",
        NpcAge? age = NpcAge.Young, byte? race = 1, byte? gender = 0, ObjectKind? copyKind = null, bool local = false)
    {
        var key = new LogicalActorKey(id, id, id, 0, kind, 0);
        var snapshot = new ActorSnapshot(key, new(id, id, id, false), name, copyKind ?? kind,
            0, 0, race, gender, (byte?)age, 0, 0, local);
        return new ActorEntry(key, name, snapshot.ObjectKind, local, [snapshot]);
    }
}
