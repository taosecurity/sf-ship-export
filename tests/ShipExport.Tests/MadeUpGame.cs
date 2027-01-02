// From the ship builder's own tests. A made-up Data folder: a tiny Starfield.esm with the few records a ship needs, a tiny Ship Vendor Framework, and a mod with
// one ship part. The FormIDs of the records that the builder looks up are the game's; everything in them is made up.
using Mutagen.Bethesda;
using Mutagen.Bethesda.Plugins;
using Mutagen.Bethesda.Plugins.Binary.Parameters;
using Mutagen.Bethesda.Starfield;
using Noggog;
using BuildKit;

namespace ShipExport.Tests;

public sealed class MadeUpGame : IDisposable
{
    static readonly WriteOptions NoGapCheck = new() { GapCheck = false };

    public string Root { get; } = Directory.CreateTempSubdirectory("sse-game-").FullName;
    public string Data { get; }

    public static FormKey Key(uint id) => new(ModKey.FromFileName("Starfield.esm"), id);

    public const uint Cockpit = 0x900, Reactor = 0x901, Engine = 0x902, Gear = 0x903, Bay = 0x904, GravDrive = 0x905, Docker = 0x906, Weapon = 0x907, Hull = 0x908, Decoration = 0x909, EngineeringHab = 0x90A, GunFlip = 0x90B, Shield = 0x90C, PoweredHab = 0x90D, MenuReactor = 0x90E, MenuEngine = 0x90F;

    public MadeUpGame()
    {
        Data = Directory.CreateDirectory(Path.Combine(Root, "Data")).FullName;
        // Cell 000025 has a number that Mutagen keeps for the game itself, and this is the game.
        Starfield().WriteToBinary(Path.Combine(Data, "Starfield.esm"), new BinaryWriteParameters { LowerRangeDisallowedHandler = new NoCheckIfLowerRangeDisallowed() });
        using (var game = new GameData(Data))
        {
            game.Open("Starfield.esm");
            var framework = Plugin.New("ShipVendorFramework.esm", PluginStyle.Light, "test", "made up");
            framework.FormLists.AddNew(ShipPluginOptions.DefaultVendor);
            framework.FormLists.AddNew("SVF_Other");
            framework.FormLists.AddNew("SVF_ShipVendorList_Location_NewAtlantis_Always");
            PluginWriter.Write(framework, Data, game, NoGapCheck);
            var parts = Plugin.New("MoreParts.esm", PluginStyle.Light, "test", "made up");
            var hull = parts.GenericBaseForms.AddNew("MoreHull");
            hull.Template.SetTo(Key(0x03058E));
            PluginWriter.Write(parts, Data, game, NoGapCheck);
            // The game update with the equipment modules: a part is one when it has this actor value.
            var modules = Plugin.New("SFBGS00D.esm", PluginStyle.Full, "test", "made up");
            var isModule = new ActorValueInformation(new FormKey(modules.ModKey, 0x08AA92), StarfieldRelease.Starfield) { EditorID = "IsModule" };
            modules.ActorValueInformation.Add(isModule);
            var module = new GenericBaseForm(new FormKey(modules.ModKey, 0x08AA00), StarfieldRelease.Starfield) { EditorID = "MadeUpModule" };
            module.Template.SetTo(Key(0x03058E));
            module.Components.Add(new PropertySheetComponent { Properties = [new ObjectProperty { ActorValue = isModule.ToLink<IActorValueInformationGetter>(), Value = 1 }] });
            modules.GenericBaseForms.Add(module);
            PluginWriter.Write(modules, Data, game, NoGapCheck);
        }
        MadeUpModel.WriteBox(Path.Combine(Data, "meshes", "Ships", "Plate.nif"), 4, 6, 2);
        MadeUpModel.WriteBox(Path.Combine(Data, "meshes", "Ships", "Floor.nif"), 4, 6, 0.1f);
        MadeUpModel.WriteBox(Path.Combine(Data, "meshes", "Items", "Mug.nif"), 0.1f, 0.1f, 0.2f);
    }

    static StarfieldMod Starfield()
    {
        var mod = Plugin.New("Starfield.esm", PluginStyle.Full, "test", "made up");

        // what a ship's own record links to, so that the release check finds everything
        foreach (uint id in new uint[] { 0x01F842, 0x037CCC, 0x037CCD }) mod.LeveledItems.Add(new LeveledItem(Key(id), StarfieldRelease.Starfield) { EditorID = $"Loot{id:X}" });
        mod.Keywords.Add(new Keyword(Key(0x249FB3), StarfieldRelease.Starfield) { EditorID = "ShipKeyword" });
        foreach (uint id in new uint[] { 0x00346E, 0x03058E }) mod.GenericBaseFormTemplates.Add(new GenericBaseFormTemplate(Key(id), StarfieldRelease.Starfield) { EditorID = $"Template{id:X}" });

        var pilot = new Npc(Key(0x2E72D1), StarfieldRelease.Starfield) { EditorID = "_BaseShipTemplate_AutopilotAI" };
        pilot.Factions.Add(new RankPlacement { Faction = Key(0x0CA539).ToLink<IFactionGetter>(), Rank = 0 });
        mod.Npcs.Add(pilot);

        var traversals = new StoredTraversalsComponent();
        traversals.Traversals.Add(new TraversalReference());
        var ship = new GenericBaseForm(Key(0x2E7450), StarfieldRelease.Starfield) { EditorID = "_BaseShipTemplate" };
        ship.Template.SetTo(Key(0x00346E));
        ship.Components.AddRange(
        [
            traversals, new AnimationGraphComponent { ANAM = "made-up.agx" }, new ExternalDataSourceComponent(), new SpaceshipAIActorComponent(),
            new SpaceshipWeaponBindingsComponent { Slot1 = 9, Slot2 = 7, Slot3 = -1 },
            new BlueprintComponent { Items = [new() { PartID = 9 }], BODSRows = { new() }, BLUF = 4, NextPartID = 10 },
            new KeywordFormComponent { Keywords = [Key(0x249FB3).ToLink<IKeywordGetter>()] }, new FullNameComponent(),
        ]);
        mod.GenericBaseForms.Add(ship);

        foreach (var (id, loot) in new[] { (0x05C0C6u, 0x01F842u), (0x05C0C8u, 0x037CCCu), (0x05C0D1u, 0x037CCDu) })
        {
            var inventory = new GenericBaseForm(Key(id), StarfieldRelease.Starfield) { EditorID = $"Inventory_{id:X}" };
            inventory.Components.Add(new AddToInventoryOnDestroyComponent { Item = Key(loot).ToNullableLink<ILeveledItemGetter>() });
            mod.GenericBaseForms.Add(inventory);
        }

        mod.Keywords.Add(new Keyword(Key(0x910), StarfieldRelease.Starfield) { EditorID = "ShipModuleManufacturerNovaGalactic" });
        mod.Keywords.Add(new Keyword(Key(0x911), StarfieldRelease.Starfield) { EditorID = "ShipManufacturerNova" });
        mod.Keywords.Add(new Keyword(Key(0x912), StarfieldRelease.Starfield) { EditorID = "ShipManufacturerTaiyo" });

        Part(mod, Cockpit, value: 0x002963, keyword: 0x910);
        Part(mod, Reactor, value: 0x001018, keyword: 0x26FE56);   // class B
        Part(mod, Engine, value: 0x00ACDC);
        Part(mod, Gear, value: 0x30B58A);
        Part(mod, Bay);
        Part(mod, GravDrive, value: 0x2BFAFD);
        Part(mod, Docker);
        // The cell that every ship's navmesh names.
        mod.Cells.Records.Add(new CellBlock { BlockNumber = 7, GroupType = GroupTypeEnum.InteriorCellBlock, SubBlocks = [new() { BlockNumber = 3, GroupType = GroupTypeEnum.InteriorCellSubBlock, Cells = [new Cell(Key(0x25), StarfieldRelease.Starfield) { EditorID = "MadeUpCell", Flags = Cell.Flag.IsInteriorCell }] }] });
        mod.Weapons.Add(new Weapon(Key(0x999), StarfieldRelease.Starfield)
        {
            EditorID = "MadeUpGun", AttackDamage = 1,
            DamageTypes = [new() { DamageType = Key(0x01EDE8).ToLink<IDamageTypeGetter>(), Value = 1 }, new() { DamageType = Key(0x023190).ToLink<IDamageTypeGetter>(), Value = 58 }],
        });
        Part(mod, Weapon).Components.Add(new FormLinkDataComponent { Links = [new() { Keyword = Key(0x0179DD).ToNullableLink<IKeywordGetter>(), LinkedForm = Key(0x999).ToNullableLink<IStarfieldMajorRecordGetter>() }] });
        // Two things that mods do: a hab that adds grav jump thrust, and a gun's variant with the Creation Kit's tag in its name.
        Part(mod, EngineeringHab, value: 0x2BFAFD);
        mod.ConstructibleObjects.Add(Recipe(0x923, Key(EngineeringHab), 0x29C471));
        mod.ConstructibleObjects.Add(Recipe(0x924, Key(GravDrive), 0x29C474));
        // A hab that adds more reactor power, thrust and shield health than the parts have, and the parts that the ship builder's menu calls a reactor, an engine and a shield.
        // The other reactor and engine aren't in the menu: their own records tell what they are.
        Part(mod, PoweredHab).Components.Add(new PropertySheetComponent { Properties = [.. new uint[] { 0x001018, 0x00ACDC, 0x24A05F }.Select(v => new ObjectProperty { ActorValue = Key(v).ToLink<IActorValueInformationGetter>(), Value = 2 })] });
        Part(mod, Shield, value: 0x24A05F);
        Part(mod, MenuReactor, value: 0x001018, keyword: 0x26FE56);
        Part(mod, MenuEngine, value: 0x00ACDC);
        mod.ConstructibleObjects.Add(Recipe(0x925, Key(PoweredHab), 0x29C471));
        mod.ConstructibleObjects.Add(Recipe(0x926, Key(MenuReactor), 0x29C475));
        mod.ConstructibleObjects.Add(Recipe(0x927, Key(MenuEngine), 0x29C46D));
        mod.ConstructibleObjects.Add(Recipe(0x928, Key(Shield), 0x29C476));
        Part(mod, GunFlip).Components.AddRange([new FullNameComponent { Name = "<ID=000048F3>Made-Up Gun" },
            new FormLinkDataComponent { Links = [new() { Keyword = Key(0x0179DD).ToNullableLink<IKeywordGetter>(), LinkedForm = Key(0x999).ToNullableLink<IStarfieldMajorRecordGetter>() }] }]);
        // A bay is known by its recipe, and a docker by a recipe that makes a list of variants.
        mod.ConstructibleObjects.Add(Recipe(0x920, Key(Bay), 0x29C470));
        mod.FormLists.Add(new FormList(Key(0x921), StarfieldRelease.Starfield) { EditorID = "DockerVariants", Items = { Key(Docker).ToLink<IStarfieldMajorRecordGetter>() } });
        mod.ConstructibleObjects.Add(Recipe(0x922, Key(0x921), 0x29C472));

        // The hull: a pack-in with a model that is turned, and a pack-in in it, also turned, with a model and what a renderer skips.
        mod.Statics.Add(new Static(Key(0x930), StarfieldRelease.Starfield) { EditorID = "Plate", Model = new Model { File = @"Ships\Plate.nif" } });
        mod.Statics.Add(new Static(Key(0x931), StarfieldRelease.Starfield) { EditorID = "Pivot", Model = new Model { File = @"Markers\Pivot.nif" } });
        mod.Lights.Add(new Light(Key(0x932), StarfieldRelease.Starfield) { EditorID = "Lamp" });
        mod.Statics.Add(new Static(Key(Decoration), StarfieldRelease.Starfield) { EditorID = "Mug", Model = new Model { File = @"Items\Mug.nif" } });
        var inner = PackIn(mod, 0x940, 0x950, (0x930, new(1, 0, 0), default), (0x931, default, default), (0x932, default, default));
        var outer = PackIn(mod, 0x941, 0x951, (0x930, new(0, 1, 0), default), (inner, new(0, 0, 2), new(0, 0, MathF.PI / 2)));
        // inside it are two decks, 3.5 m apart
        mod.Statics.Add(new Static(Key(0x933), StarfieldRelease.Starfield) { EditorID = "MadeUpFloor", Model = new Model { File = @"Ships\Floor.nif" } });
        var inside = PackIn(mod, 0x942, 0x952, (0x933, default, default), (0x933, new(0, 0, 3.5f), default));
        Part(mod, Hull).Components.Add(new FormLinkDataComponent { Links =
        [
            new() { Keyword = Key(0x00662F).ToNullableLink<IKeywordGetter>(), LinkedForm = Key(outer).ToNullableLink<IStarfieldMajorRecordGetter>() },
            new() { Keyword = Key(0x0055E9).ToNullableLink<IKeywordGetter>(), LinkedForm = Key(inside).ToNullableLink<IStarfieldMajorRecordGetter>() },
        ] });
        return mod;
    }

    static ConstructibleObject Recipe(uint id, FormKey makes, uint category)
    {
        var recipe = new ConstructibleObject(Key(id), StarfieldRelease.Starfield) { EditorID = $"Recipe{id:X}", RecipeFilters = [Key(category).ToLink<IKeywordGetter>()] };
        recipe.CreatedObject.SetTo(makes);
        return recipe;
    }

    static GenericBaseForm Part(StarfieldMod mod, uint id, uint value = 0, uint keyword = 0)
    {
        var part = new GenericBaseForm(Key(id), StarfieldRelease.Starfield) { EditorID = $"Part{id:X}" };
        part.Template.SetTo(Key(0x03058E));
        if (value != 0) part.Components.Add(new PropertySheetComponent { Properties = [new ObjectProperty { ActorValue = Key(value).ToLink<IActorValueInformationGetter>(), Value = 1 }] });
        if (keyword != 0) part.Components.Add(new KeywordFormComponent { Keywords = [Key(keyword).ToLink<IKeywordGetter>()] });
        mod.GenericBaseForms.Add(part);
        return part;
    }

    static uint PackIn(StarfieldMod mod, uint id, uint cellId, params (uint Base, P3Float Position, P3Float Rotation)[] things)
    {
        var cell = new Cell(Key(cellId), StarfieldRelease.Starfield) { EditorID = $"Cell{cellId:X}" };
        foreach (var (thing, position, rotation) in things)
        {
            var placed = new PlacedObject(mod) { Position = position, Rotation = rotation };
            placed.Base.SetTo(Key(thing));
            cell.Temporary.Add(placed);
        }
        mod.Cells.Add(new CellBlock
        {
            BlockNumber = (int)(cellId % 10), GroupType = GroupTypeEnum.InteriorCellBlock,
            SubBlocks = [new CellSubBlock { BlockNumber = (int)(cellId / 10 % 10), GroupType = GroupTypeEnum.InteriorCellSubBlock, Cells = [cell] }],
        });
        var packIn = new PackIn(Key(id), StarfieldRelease.Starfield) { EditorID = $"PackIn{id:X}", ObjectBounds = new() { First = new(-1, -2, -3), Second = new(1, 2, 3) } };
        packIn.Cell.SetTo(cell);
        mod.PackIns.Add(packIn);
        return id;
    }

    /// <summary>A whole ship of nine parts, one on each line; the hull has the ID 40, and the ID and line of the others follow the order of the constants.</summary>
    public const string Ship = """
        {
          "shipFile": 1,
          "name": "Test Runner",
          "designer": null,
          "madeBy": "a test",
          "gameVersion": null,
          "template": null,
          "weaponGroups": [7, null, null],
          "parts": [
            { "id": 0, "part": "000900:Starfield.esm", "name": "Cockpit", "position": [0, 10, 0], "rotation": [0, 0, 0], "paint": [[0.156863, 0.156863, 0.156863], "#50622B", null] },
            { "id": 1, "part": "000901:Starfield.esm", "position": [0, 0, 0], "rotation": [0, 0, 0], "paint": null },
            { "id": 2, "part": "000902:Starfield.esm", "position": [0, -10, 0], "rotation": [0, 0, 0], "paint": null },
            { "id": 3, "part": "000903:Starfield.esm", "position": [0, 0, -4], "rotation": [0, 0, 0], "paint": null },
            { "id": 4, "part": "000904:Starfield.esm", "position": [0, 4, -4], "rotation": [0, 0, 0], "paint": null },
            { "id": 5, "part": "000905:Starfield.esm", "position": [0, 4, 0], "rotation": [0, 0, 0], "paint": null },
            { "id": 6, "part": "000906:Starfield.esm", "position": [0, 4, 4], "rotation": [0, 0, 0], "paint": null },
            { "id": 7, "part": "000907:Starfield.esm", "position": [4, 4, 0], "rotation": [0, 0, 0], "paint": null },
            { "id": 40, "part": "000908:Starfield.esm", "position": [100, 0, 0], "rotation": [0, 0, 1.5707964], "paint": ["#FF0000", null, [0, 0, 1]] }
          ],
          "decorations": [],
          "plugins": ["Starfield.esm"]
        }
        """;

    public void Dispose() { try { Directory.Delete(Root, true); } catch (IOException) { } }
}
