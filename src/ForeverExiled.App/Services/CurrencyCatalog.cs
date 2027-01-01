using System.Globalization;
using System.Text.Json;
using ForeverExiled.App.Models;

namespace ForeverExiled.App.Services;

/// <summary>
/// Cached names/icons/categories for metadata ids in the exchange feed, plus the public league list.
/// The trade-data endpoints are downloaded once and retained; they provide labels, not prices.
/// </summary>
public sealed class CurrencyCatalog
{
    private const int CurrentCatalogSchemaVersion = 11;
    private static readonly Uri StaticUri = new("https://www.pathofexile.com/api/trade/data/static");
    private static readonly Uri ItemsUri = new("https://www.pathofexile.com/api/trade/data/items");
    private static readonly Uri LeaguesUri = new("https://api.pathofexile.com/leagues?type=main&limit=50");
    private static readonly TimeSpan RefreshAge = TimeSpan.FromDays(7);

    private sealed record ExchangeMetadataAlias(
        string CatalogAlias,
        string DisplayName,
        string Category,
        string FallbackImage);

    // Exact generated catalog art shared by the exchange feed's Tattoo icon families.
    private const string CommonDexTattooFallbackImage = "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQW5jZXN0b3JzL0NvbW1vbkRleFRhdHR0b29FcXVpcG1lbnQiLCJzY2FsZSI6MX1d/de9fca75ad/CommonDexTatttooEquipment.png";
    private const string CommonStrTattooFallbackImage = "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQW5jZXN0b3JzL0NvbW1vblN0clRhdHR0b29FcXVpcG1lbnQiLCJzY2FsZSI6MX1d/5cf69ce758/CommonStrTatttooEquipment.png";
    private const string CommonIntTattooFallbackImage = "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQW5jZXN0b3JzL0NvbW1vbkludFRhdHR0b29FcXVpcG1lbnQiLCJzY2FsZSI6MX1d/ccfb032651/CommonIntTatttooEquipment.png";
    private const string JourneyTattooFallbackImage = "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQW5jZXN0b3JzL1VuaXF1ZTNUYXR0dG9vRXF1aXBtZW50Iiwic2NhbGUiOjF9XQ/f83d9c508a/Unique3TatttooEquipment.png";

    // Faustus metadata IDs do not always resemble the trade catalog's item alias or art filename.
    // Canonical labels come from the supplied Faustus name map or exact trade-catalog matches;
    // catalog aliases and fallback image paths are copied from the trade catalog, never inferred.
    private static readonly IReadOnlyDictionary<string, ExchangeMetadataAlias> ExchangeMetadataAliases =
        new Dictionary<string, ExchangeMetadataAlias>(StringComparer.OrdinalIgnoreCase)
        {
            // Metadata/Items/Currency/CurrencyDuplicateShard -> Mirror Shard / MirrorShard.png
            ["duplicateshard"] = new("MirrorShard", "Mirror Shard", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvTWlycm9yU2hhcmQiLCJzY2FsZSI6MX1d/698183ea2b/MirrorShard.png"),
            // Metadata/Items/Currency/CurrencyAfflictionRerollClusterEnchant -> Refracting Fog / Delirium.png
            ["afflictionrerollclusterenchant"] = new("Delirium", "Refracting Fog", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsaXJpdW0iLCJzY2FsZSI6MX1d/e343b7ca20/Delirium.png"),
            // Metadata/Items/Currency/RunegraftBuffScaling -> Runegraft of the Warp / VillageRune11.png
            ["runegraftbuffscaling"] = new("VillageRune11", "Runegraft of the Warp", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmUxMSIsInNjYWxlIjoxfV0/3a56530c4f/VillageRune11.png"),
            // Metadata/Items/Currency/CurrencyFractureRare -> Fracturing Orb / FracturingOrbCombined.png
            ["fracturerare"] = new("FracturingOrbCombined", "Fracturing Orb", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRnJhY3R1cmluZ09yYkNvbWJpbmVkIiwic2NhbGUiOjF9XQ/3fb18e8a5b/FracturingOrbCombined.png"),
            // Metadata/Items/Currency/CurrencyHellscapeUpgradeModTier -> Tainted Divine Teardrop.
            ["hellscapeupgrademodtier"] = new("HellscapeTeardropOrb", "Tainted Divine Teardrop", "Tainted Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvSGVsbHNjYXBlL0hlbGxzY2FwZVRlYXJkcm9wT3JiIiwic2NhbGUiOjF9XQ/0d251b9d52/HellscapeTeardropOrb.png"),
            // Metadata/Items/Currency/CurrencyHellscapeModValues -> Volatile Vaal Orb / VolatileVaalOrb.png
            ["hellscapemodvalues"] = new("VolatileVaalOrb", "Volatile Vaal Orb", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvVm9sYXRpbGVWYWFsT3JiIiwic2NhbGUiOjF9XQ/9bcdda2c63/VolatileVaalOrb.png"),
            // Metadata/Items/Currency/MushruneUber -> Prismatic Oil / PrismaticOil.png
            ["mushruneuber"] = new("PrismaticOil", "Prismatic Oil", "Oils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvT2lscy9QcmlzbWF0aWNPaWwiLCJzY2FsZSI6MX1d/271183afbe/PrismaticOil.png"),
            // Metadata/Items/Currency/AncestralTattooArohongui5 shares the CommonInt tattoo icon.
            ["ancestraltattooarohongui5"] = new("CommonIntTatttooEquipment", "Tattoo of the Arohongui Shaman", "Tattoos", CommonIntTattooFallbackImage),
            // The old ID now means Veiled Exalted Orb; the reintroduced Veiled Chaos Orb has a new ID.
            ["rerollrareveiled"] = new("VeiledExaltedOrb", "Veiled Exalted Orb", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvVmVpbGVkRXhhbHRlZE9yYiIsInNjYWxlIjoxfV0/976e8acb0b/VeiledExaltedOrb.png"),
            // Metadata/Items/Currency/CurrencyRerollRareVeiledChaos -> Veiled Chaos Orb / VeiledChaosOrb.png
            ["rerollrareveiledchaos"] = new("VeiledChaosOrb", "Veiled Chaos Orb", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvVmVpbGVkQ2hhb3NPcmIiLCJzY2FsZSI6MX1d/fd913b89d0/VeiledChaosOrb.png"),

            // Exchange IDs can differ from the trade catalog's item IDs. Explicit crosswalks below
            // use catalog names and image paths; Tattoos without per-item trade art use their exact
            // shared catalog icon for the base-attribute or Journey family.
            // MapFragments metadata IDs do not always match the trade catalog's item IDs or names.
            ["abysspinnaclekeyghastly"] = new("BossEntranceKeyGhastly", "Zorath's Eye of the Endless", "Fragments", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvUXVlc3RJdGVtcy9Cb3NzRW50cmFuY2VLZXlHaGFzdGx5Iiwic2NhbGUiOjF9XQ/11a33ce8d4/BossEntranceKeyGhastly.png"),
            ["abysspinnaclekeyhypnotic"] = new("BossEntranceKeyRiveted", "Zorath's Eye of the Inevitable", "Fragments", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvUXVlc3RJdGVtcy9Cb3NzRW50cmFuY2VLZXlSaXZldGVkIiwic2NhbGUiOjF9XQ/4e4bf74ba9/BossEntranceKeyRiveted.png"),
            ["abysspinnaclekeymurderous"] = new("BossEntranceKeyMurderous", "Zorath's Eye of Malevolence", "Fragments", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvUXVlc3RJdGVtcy9Cb3NzRW50cmFuY2VLZXlNdXJkZXJvdXMiLCJzY2FsZSI6MX1d/8c71224880/BossEntranceKeyMurderous.png"),
            ["abysspinnaclekeysearching"] = new("BossEntranceKeySearching", "Zorath's Eye of Authority", "Fragments", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvUXVlc3RJdGVtcy9Cb3NzRW50cmFuY2VLZXlTZWFyY2hpbmciLCJzY2FsZSI6MX1d/73718f7538/BossEntranceKeySearching.png"),
            ["augurybosskey"] = new("AuguryBossFragment", "Cursed Poppet", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9BdWd1cnlCb3NzRnJhZ21lbnQiLCJzY2FsZSI6MX1d/e712f203bf/AuguryBossFragment.png"),
            ["ritualbossfragment"] = new("VoodooKingEffigy", "An Audience With The King", "Fragments", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQXptZXJpL1Zvb2Rvb0tpbmdFZmZpZ3kiLCJzY2FsZSI6MX1d/55e8fd8f34/VoodooKingEffigy.png"),
            // Complete the remaining exchange Fragment IDs using exact name/image pairs from data/items.
            ["elderfragment1"] = new("AtlasMapGuardianFire", "Fragment of Enslavement", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9BdGxhc01hcEd1YXJkaWFuRmlyZSIsInNjYWxlIjoxfV0/7497ffd64d/AtlasMapGuardianFire.png"),
            ["elderfragment2"] = new("AtlasMapGuardianLightning", "Fragment of Eradication", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9BdGxhc01hcEd1YXJkaWFuTGlnaHRuaW5nIiwic2NhbGUiOjF9XQ/e6e792e80e/AtlasMapGuardianLightning.png"),
            ["elderfragment3"] = new("AtlasMapGuardianHoly", "Fragment of Constriction", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9BdGxhc01hcEd1YXJkaWFuSG9seSIsInNjYWxlIjoxfV0/b9ef66f983/AtlasMapGuardianHoly.png"),
            ["elderfragment4"] = new("AtlasMapGuardianChaos", "Fragment of Purification", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9BdGxhc01hcEd1YXJkaWFuQ2hhb3MiLCJzY2FsZSI6MX1d/7938e7a7ee/AtlasMapGuardianChaos.png"),
            ["fearkey"] = new("AngerBossMemoryKey", "Echo of Trauma", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9BbmdlckJvc3NNZW1vcnlLZXkiLCJzY2FsZSI6MX1d/dd51600b23/AngerBossMemoryKey.png"),
            ["harvestbosskey"] = new("OshabiMap", "Sacred Blossom", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9Pc2hhYmlNYXAiLCJzY2FsZSI6MX1d/ae20ec4d5f/OshabiMap.png"),
            ["ignorancekey"] = new("IgnoranceBossMemoryKey", "Echo of Loneliness", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9JZ25vcmFuY2VCb3NzTWVtb3J5S2V5Iiwic2NhbGUiOjF9XQ/f297c3c619/IgnoranceBossMemoryKey.png"),
            ["legionfragmenteternal"] = new("EternalEmpireFragment", "Timeless Eternal Emblem", "Timeless Emblems", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9FdGVybmFsRW1waXJlRnJhZ21lbnQiLCJzY2FsZSI6MX1d/974fcca603/EternalEmpireFragment.png"),
            ["legionfragmentkarui"] = new("KaruiFragment", "Timeless Karui Emblem", "Timeless Emblems", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9LYXJ1aUZyYWdtZW50Iiwic2NhbGUiOjF9XQ/c616b0ee65/KaruiFragment.png"),
            ["legionfragmentmaraketh"] = new("MarakethFragment", "Timeless Maraketh Emblem", "Timeless Emblems", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9NYXJha2V0aEZyYWdtZW50Iiwic2NhbGUiOjF9XQ/a81c4968ab/MarakethFragment.png"),
            ["legionfragmenttemplar"] = new("TemplarFragment", "Timeless Templar Emblem", "Timeless Emblems", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9UZW1wbGFyRnJhZ21lbnQiLCJzY2FsZSI6MX1d/e7ede9f816/TemplarFragment.png"),
            ["legionfragmentvaal"] = new("VaalFragment", "Timeless Vaal Emblem", "Timeless Emblems", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9WYWFsRnJhZ21lbnQiLCJzY2FsZSI6MX1d/1f8bc8f5ad/VaalFragment.png"),
            ["mastermindslair"] = new("CatarinaToken", "Syndicate Medallion", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9DYXRhcmluYVRva2VuIiwic2NhbGUiOjF9XQ/e8d8cc5155/CatarinaToken.png"),
            ["offeringtothegoddesstribute"] = new("LabyrinthHarvest", "Tribute to the Goddess", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9MYWJ5cmludGhIYXJ2ZXN0Iiwic2NhbGUiOjF9XQ/81054ff374/LabyrinthHarvest.png"),
            ["shaperfragment1"] = new("FragmentPhoenix", "Fragment of the Phoenix", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9BdGxhc01hcHMvRnJhZ21lbnRQaG9lbml4Iiwic2NhbGUiOjF9XQ/3091d971ad/FragmentPhoenix.png"),
            ["shaperfragment2"] = new("FragmentMinotaur", "Fragment of the Minotaur", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9BdGxhc01hcHMvRnJhZ21lbnRNaW5vdGF1ciIsInNjYWxlIjoxfV0/e976236f7a/FragmentMinotaur.png"),
            ["shaperfragment3"] = new("FragmentChimera", "Fragment of the Chimera", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9BdGxhc01hcHMvRnJhZ21lbnRDaGltZXJhIiwic2NhbGUiOjF9XQ/191b838e55/FragmentChimera.png"),
            ["shaperfragment4"] = new("FragmentHydra", "Fragment of the Hydra", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9BdGxhc01hcHMvRnJhZ21lbnRIeWRyYSIsInNjYWxlIjoxfV0/975dcd6b1c/FragmentHydra.png"),
            ["sirusfragment1"] = new("HunterFragment", "Al-Hezmin's Crest", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9IdW50ZXJGcmFnbWVudCIsInNjYWxlIjoxfV0/3ad268c533/HunterFragment.png"),
            ["sirusfragment2"] = new("CrusaderFragment", "Baran's Crest", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9DcnVzYWRlckZyYWdtZW50Iiwic2NhbGUiOjF9XQ/3e2fecf3bc/CrusaderFragment.png"),
            ["sirusfragment3"] = new("WarlordFragment", "Drox's Crest", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9XYXJsb3JkRnJhZ21lbnQiLCJzY2FsZSI6MX1d/3d735a8303/WarlordFragment.png"),
            ["sirusfragment4"] = new("RedeemerFragment", "Veritania's Crest", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9SZWRlZW1lckZyYWdtZW50Iiwic2NhbGUiOjF9XQ/86d22a34cc/RedeemerFragment.png"),
            ["uberbosskeyuberelder"] = new("UberBossKeyElder", "Decaying Fragment", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9VYmVyQm9zc0tleUVsZGVyIiwic2NhbGUiOjF9XQ/42d1e96e4e/UberBossKeyElder.png"),
            ["uberelderfragment1"] = new("UberElder01", "Fragment of Terror", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9VYmVyRWxkZXIwMSIsInNjYWxlIjoxfV0/322988dd38/UberElder01.png"),
            ["uberelderfragment2"] = new("UberElder02", "Fragment of Emptiness", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9VYmVyRWxkZXIwMiIsInNjYWxlIjoxfV0/085f7abd0b/UberElder02.png"),
            ["uberelderfragment4"] = new("UberElder04", "Fragment of Knowledge", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9VYmVyRWxkZXIwNCIsInNjYWxlIjoxfV0/096ec774b0/UberElder04.png"),
            // CurrencyAddModToRare and CurrencyRemoveMod are deliberately excluded: the generated
            // name map and the supplied catalog disagree on those two base IDs.
            // Additional exact catalog crosswalks cover fragment, resonator, and thread metadata IDs.
            ["addmodtorareelder"] = new("ElderExaltedOrb", "Elder's Exalted Orb", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2VjcmV0c29mdGhlQXRsYXMvRWxkZXJFeGFsdGVkT3JiIiwic2NhbGUiOjF9XQ/06f31a048c/ElderExaltedOrb.png"),
            ["addmodtorareoriginator"] = new("OriginatorsExaltedOrb", "Originator's Exalted Orb", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2VjcmV0c29mdGhlQXRsYXMvT3JpZ2luYXRvcnNFeGFsdGVkT3JiIiwic2NhbGUiOjF9XQ/49732248b0/OriginatorsExaltedOrb.png"),
            ["addmodtorareshaper"] = new("ShaperExaltedOrb", "Shaper's Exalted Orb", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2VjcmV0c29mdGhlQXRsYXMvU2hhcGVyRXhhbHRlZE9yYiIsInNjYWxlIjoxfV0/a8cac8676e/ShaperExaltedOrb.png"),
            ["addzanainfluence"] = new("ZanaPinnacleOrb1", "Orb of Remembrance", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2VjcmV0c29mdGhlQXRsYXMvWmFuYVBpbm5hY2xlT3JiMSIsInNjYWxlIjoxfV0/c91033d1be/ZanaPinnacleOrb1.png"),
            ["afflictionorbarmour"] = new("DeliriumOrbArmour", "Armoursmith's Delirium Orb", "Delirium Orbs", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsaXJpdW0vRGVsaXJpdW1PcmJBcm1vdXIiLCJzY2FsZSI6MX1d/c00fa9e1a3/DeliriumOrbArmour.png"),
            ["afflictionorbblight"] = new("DeliriumOrbBlight", "Blighted Delirium Orb", "Delirium Orbs", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsaXJpdW0vRGVsaXJpdW1PcmJCbGlnaHQiLCJzY2FsZSI6MX1d/e65965e8bd/DeliriumOrbBlight.png"),
            ["afflictionorbcurrency"] = new("DeliriumOrbCurrency", "Fine Delirium Orb", "Delirium Orbs", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsaXJpdW0vRGVsaXJpdW1PcmJDdXJyZW5jeSIsInNjYWxlIjoxfV0/a0ccb93233/DeliriumOrbCurrency.png"),
            ["afflictionorbgems"] = new("DeliriumOrbGems", "Thaumaturge's Delirium Orb", "Delirium Orbs", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsaXJpdW0vRGVsaXJpdW1PcmJHZW1zIiwic2NhbGUiOjF9XQ/027802e844/DeliriumOrbGems.png"),
            ["afflictionorbmaps"] = new("DeliriumOrbMaps", "Cartographer's Delirium Orb", "Delirium Orbs", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsaXJpdW0vRGVsaXJpdW1PcmJNYXBzIiwic2NhbGUiOjF9XQ/0e2be34e49/DeliriumOrbMaps.png"),
            ["afflictionorbtrinkets"] = new("DeliriumOrbTrinkets", "Jeweller's Delirium Orb", "Delirium Orbs", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsaXJpdW0vRGVsaXJpdW1PcmJUcmlua2V0cyIsInNjYWxlIjoxfV0/165e84bd2a/DeliriumOrbTrinkets.png"),
            ["afflictionorbuniques"] = new("DeliriumOrbUniques", "Singular Delirium Orb", "Delirium Orbs", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsaXJpdW0vRGVsaXJpdW1PcmJVbmlxdWVzIiwic2NhbGUiOjF9XQ/f8eb9f0b63/DeliriumOrbUniques.png"),
            ["afflictionorbweapons"] = new("DeliriumOrbWeapons", "Blacksmith's Delirium Orb", "Delirium Orbs", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsaXJpdW0vRGVsaXJpdW1PcmJXZWFwb25zIiwic2NhbGUiOjF9XQ/eaa6f85f6c/DeliriumOrbWeapons.png"),
            ["afflictionshard"] = new("DeliriumSplinter", "Simulacrum Splinter", "Splinters", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9EZWxpcml1bVNwbGludGVyIiwic2NhbGUiOjF9XQ/b36d2fcff6/DeliriumSplinter.png"),
            // Exchange fragment IDs use legacy metadata/art names; pin them to exact trade-catalog crosswalks.
            ["afflictionfragment"] = new("DeliriumFragment", "Simulacrum", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9EZWxpcml1bUZyYWdtZW50Iiwic2NhbGUiOjF9XQ/7f29157183/DeliriumFragment.png"),
            ["benevolencekey"] = new("BenevolenceBossMemoryKey", "Echo of Reverence", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9CZW5ldm9sZW5jZUJvc3NNZW1vcnlLZXkiLCJzY2FsZSI6MX1d/ca22192d81/BenevolenceBossMemoryKey.png"),
            ["offeringtothegoddessgift"] = new("LabyrinthHarvestInfused1", "Gift to the Goddess", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9MYWJ5cmludGhIYXJ2ZXN0SW5mdXNlZDEiLCJzY2FsZSI6MX1d/a5254d7933/LabyrinthHarvestInfused1.png"),
            ["offeringtothegoddessdedication"] = new("LabyrinthHarvestInfused2", "Dedication to the Goddess", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9MYWJ5cmludGhIYXJ2ZXN0SW5mdXNlZDIiLCJzY2FsZSI6MX1d/31d582aac1/LabyrinthHarvestInfused2.png"),
            ["uberelderfragment3"] = new("UberElder03", "Fragment of Shape", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9VYmVyRWxkZXIwMyIsInNjYWxlIjoxfV0/4a8c196777/UberElder03.png"),
            // These rows had no usable per-item artwork; use the shared art validated in the trade catalog.
            ["ancestraltattooarohongui1"] = new("Tattoo of the Arohongui Moonwarden", "Tattoo of the Arohongui Moonwarden", "Tattoos", CommonDexTattooFallbackImage),
            ["ancestraltattooarohongui2"] = new("Tattoo of the Arohongui Scout", "Tattoo of the Arohongui Scout", "Tattoos", CommonDexTattooFallbackImage),
            ["ancestraltattooarohongui3"] = new("Tattoo of the Arohongui Warrior", "Tattoo of the Arohongui Warrior", "Tattoos", CommonDexTattooFallbackImage),
            ["ancestraltattooarohongui4"] = new("Tattoo of the Arohongui Warmonger", "Tattoo of the Arohongui Warmonger", "Tattoos", CommonIntTattooFallbackImage),
            ["ancestraltattoohinekora1"] = new("Tattoo of the Hinekora Warrior", "Tattoo of the Hinekora Warrior", "Tattoos", CommonIntTattooFallbackImage),
            ["ancestraltattoohinekora2"] = new("Tattoo of the Hinekora Deathwarden", "Tattoo of the Hinekora Deathwarden", "Tattoos", CommonIntTattooFallbackImage),
            ["ancestraltattoohinekora3"] = new("Tattoo of the Hinekora Shaman", "Tattoo of the Hinekora Shaman", "Tattoos", CommonIntTattooFallbackImage),
            ["ancestraltattoohinekora4"] = new("Tattoo of the Hinekora Storyteller", "Tattoo of the Hinekora Storyteller", "Tattoos", CommonIntTattooFallbackImage),
            ["ancestraltattoohinekora5"] = new("Tattoo of the Hinekora Warmonger", "Tattoo of the Hinekora Warmonger", "Tattoos", CommonIntTattooFallbackImage),
            ["ancestraltattookitava1"] = new("Tattoo of the Kitava Blood Drinker", "Tattoo of the Kitava Blood Drinker", "Tattoos", CommonStrTattooFallbackImage),
            ["ancestraltattookitava2"] = new("Tattoo of the Kitava Rebel", "Tattoo of the Kitava Rebel", "Tattoos", CommonStrTattooFallbackImage),
            ["ancestraltattookitava3"] = new("Tattoo of the Kitava Warrior", "Tattoo of the Kitava Warrior", "Tattoos", CommonStrTattooFallbackImage),
            ["ancestraltattookitava4"] = new("Tattoo of the Kitava Heart Eater", "Tattoo of the Kitava Heart Eater", "Tattoos", CommonIntTattooFallbackImage),
            ["ancestraltattookitava5"] = new("Tattoo of the Kitava Shaman", "Tattoo of the Kitava Shaman", "Tattoos", CommonStrTattooFallbackImage),
            ["ancestraltattoongamahu1"] = new("Tattoo of the Ngamahu Firewalker", "Tattoo of the Ngamahu Firewalker", "Tattoos", CommonStrTattooFallbackImage),
            ["ancestraltattoongamahu2"] = new("Tattoo of the Ngamahu Shaman", "Tattoo of the Ngamahu Shaman", "Tattoos", CommonStrTattooFallbackImage),
            ["ancestraltattoongamahu3"] = new("Tattoo of the Ngamahu Warrior", "Tattoo of the Ngamahu Warrior", "Tattoos", CommonStrTattooFallbackImage),
            ["ancestraltattoongamahu4"] = new("Tattoo of the Ngamahu Warmonger", "Tattoo of the Ngamahu Warmonger", "Tattoos", CommonStrTattooFallbackImage),
            ["ancestraltattoongamahu5"] = new("Tattoo of the Ngamahu Woodcarver", "Tattoo of the Ngamahu Woodcarver", "Tattoos", CommonStrTattooFallbackImage),
            ["ancestraltattooramako1"] = new("Tattoo of the Ramako Scout", "Tattoo of the Ramako Scout", "Tattoos", CommonDexTattooFallbackImage),
            ["ancestraltattooramako2"] = new("Tattoo of the Ramako Archer", "Tattoo of the Ramako Archer", "Tattoos", CommonDexTattooFallbackImage),
            ["ancestraltattooramako3"] = new("Tattoo of the Ramako Sniper", "Tattoo of the Ramako Sniper", "Tattoos", CommonDexTattooFallbackImage),
            ["ancestraltattooramako4"] = new("Tattoo of the Ramako Fleetfoot", "Tattoo of the Ramako Fleetfoot", "Tattoos", CommonDexTattooFallbackImage),
            ["ancestraltattooramako5"] = new("Tattoo of the Ramako Shaman", "Tattoo of the Ramako Shaman", "Tattoos", CommonDexTattooFallbackImage),
            ["ancestraltattoorongokurai1"] = new("Tattoo of the Rongokurai Warrior", "Tattoo of the Rongokurai Warrior", "Tattoos", CommonStrTattooFallbackImage),
            ["ancestraltattoorongokurai2"] = new("Tattoo of the Rongokurai Brute", "Tattoo of the Rongokurai Brute", "Tattoos", CommonStrTattooFallbackImage),
            ["ancestraltattoorongokurai3"] = new("Tattoo of the Rongokurai Goliath", "Tattoo of the Rongokurai Goliath", "Tattoos", CommonStrTattooFallbackImage),
            ["ancestraltattoorongokurai4"] = new("Tattoo of the Rongokurai Turtle", "Tattoo of the Rongokurai Turtle", "Tattoos", CommonIntTattooFallbackImage),
            ["ancestraltattoorongokurai5"] = new("Tattoo of the Rongokurai Guard", "Tattoo of the Rongokurai Guard", "Tattoos", CommonStrTattooFallbackImage),
            ["ancestraltattoospecialunique3"] = new("Journey Tattoo of the Body", "Journey Tattoo of the Body", "Tattoos", JourneyTattooFallbackImage),
            ["ancestraltattoospecialunique4"] = new("Journey Tattoo of the Mind", "Journey Tattoo of the Mind", "Tattoos", JourneyTattooFallbackImage),
            ["ancestraltattoospecialunique5"] = new("Unique3TatttooEquipment", "Journey Tattoo of the Soul", "Tattoos", JourneyTattooFallbackImage),
            ["ancestraltattootasalio1"] = new("Tattoo of the Tasalio Bladedancer", "Tattoo of the Tasalio Bladedancer", "Tattoos", CommonStrTattooFallbackImage),
            ["ancestraltattootasalio2"] = new("Tattoo of the Tasalio Tideshifter", "Tattoo of the Tasalio Tideshifter", "Tattoos", CommonDexTattooFallbackImage),
            ["ancestraltattootasalio3"] = new("Tattoo of the Tasalio Shaman", "Tattoo of the Tasalio Shaman", "Tattoos", CommonIntTattooFallbackImage),
            ["ancestraltattootasalio4"] = new("Tattoo of the Tasalio Warrior", "Tattoo of the Tasalio Warrior", "Tattoos", CommonDexTattooFallbackImage),
            ["ancestraltattootasalio5"] = new("Tattoo of the Tasalio Scout", "Tattoo of the Tasalio Scout", "Tattoos", CommonDexTattooFallbackImage),
            ["ancestraltattootawhoa1"] = new("Tattoo of the Tawhoa Naturalist", "Tattoo of the Tawhoa Naturalist", "Tattoos", CommonDexTattooFallbackImage),
            ["ancestraltattootawhoa2"] = new("Tattoo of the Tawhoa Scout", "Tattoo of the Tawhoa Scout", "Tattoos", CommonDexTattooFallbackImage),
            ["ancestraltattootawhoa3"] = new("Tattoo of the Tawhoa Warrior", "Tattoo of the Tawhoa Warrior", "Tattoos", CommonIntTattooFallbackImage),
            ["ancestraltattootawhoa4"] = new("CommonDexTatttooEquipment", "Tattoo of the Tawhoa Herbalist", "Tattoos", CommonDexTattooFallbackImage),
            ["ancestraltattootawhoa5"] = new("Tattoo of the Tawhoa Shaman", "Tattoo of the Tawhoa Shaman", "Tattoos", CommonIntTattooFallbackImage),
            // The Tukohama Shaman uses the common Strength tattoo icon, not the Intelligence variant.
            ["ancestraltattootukohama1"] = new("Tattoo of the Tukohama Shaman", "Tattoo of the Tukohama Shaman", "Tattoos", CommonStrTattooFallbackImage),
            ["ancestraltattootukohama2"] = new("Tattoo of the Tukohama Warrior", "Tattoo of the Tukohama Warrior", "Tattoos", CommonStrTattooFallbackImage),
            ["ancestraltattootukohama3"] = new("Tattoo of the Tukohama Brawler", "Tattoo of the Tukohama Brawler", "Tattoos", CommonStrTattooFallbackImage),
            ["ancestraltattootukohama4"] = new("Tattoo of the Tukohama Warmonger", "Tattoo of the Tukohama Warmonger", "Tattoos", CommonStrTattooFallbackImage),
            ["ancestraltattootukohama5"] = new("Tattoo of the Tukohama Warcaller", "Tattoo of the Tukohama Warcaller", "Tattoos", CommonStrTattooFallbackImage),
            ["ancestraltattoovalako1"] = new("Tattoo of the Valako Stormrider", "Tattoo of the Valako Stormrider", "Tattoos", CommonIntTattooFallbackImage),
            ["ancestraltattoovalako2"] = new("Tattoo of the Valako Scout", "Tattoo of the Valako Scout", "Tattoos", CommonIntTattooFallbackImage),
            ["ancestraltattoovalako3"] = new("Tattoo of the Valako Warrior", "Tattoo of the Valako Warrior", "Tattoos", CommonIntTattooFallbackImage),
            ["ancestraltattoovalako4"] = new("CommonStrTatttooEquipment", "Tattoo of the Valako Shieldbearer", "Tattoos", CommonStrTattooFallbackImage),
            ["ancestraltattoovalako5"] = new("CommonIntTatttooEquipment", "Tattoo of the Valako Shaman", "Tattoos", CommonIntTattooFallbackImage),
            ["astrolabeabyss"] = new("AtlasMissionAbyss", "Lightless Astrolabe", "Astrolabes", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQXRsYXMvQXRsYXNNaXNzaW9uQWJ5c3MiLCJzY2FsZSI6MX1d/884b53d9f6/AtlasMissionAbyss.png"),
            ["astrolabebestiary"] = new("AtlasMissionBestiary", "Feral Astrolabe", "Astrolabes", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQXRsYXMvQXRsYXNNaXNzaW9uQmVzdGlhcnkiLCJzY2FsZSI6MX1d/060e272614/AtlasMissionBestiary.png"),
            ["astrolabebetrayal"] = new("AtlasMissionBetrayal", "Immortal Astrolabe", "Astrolabes", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQXRsYXMvQXRsYXNNaXNzaW9uQmV0cmF5YWwiLCJzY2FsZSI6MX1d/448fbf5692/AtlasMissionBetrayal.png"),
            ["astrolabeblight"] = new("AtlasMissionBlight", "Fungal Astrolabe", "Astrolabes", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQXRsYXMvQXRsYXNNaXNzaW9uQmxpZ2h0Iiwic2NhbGUiOjF9XQ/62a79d83f1/AtlasMissionBlight.png"),
            ["astrolabebreach"] = new("AtlasMissionBreach", "Grasping Astrolabe", "Astrolabes", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQXRsYXMvQXRsYXNNaXNzaW9uQnJlYWNoIiwic2NhbGUiOjF9XQ/226b66c8ee/AtlasMissionBreach.png"),
            ["astrolabeexpedition"] = new("AtlasMissionExpedition", "Runic Astrolabe", "Astrolabes", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQXRsYXMvQXRsYXNNaXNzaW9uRXhwZWRpdGlvbiIsInNjYWxlIjoxfV0/15d1064e1b/AtlasMissionExpedition.png"),
            ["astrolabeincursion"] = new("AtlasMissionIncursion", "Royal Astrolabe", "Astrolabes", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQXRsYXMvQXRsYXNNaXNzaW9uSW5jdXJzaW9uIiwic2NhbGUiOjF9XQ/d689de7ec1/AtlasMissionIncursion.png"),
            ["astrolabelegion"] = new("AtlasMissionLegion", "Timeless Astrolabe", "Astrolabes", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQXRsYXMvQXRsYXNNaXNzaW9uTGVnaW9uIiwic2NhbGUiOjF9XQ/0d281bcde3/AtlasMissionLegion.png"),
            ["astrolaberitual"] = new("AtlasMissionRitual", "Nameless Astrolabe", "Astrolabes", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQXRsYXMvQXRsYXNNaXNzaW9uUml0dWFsIiwic2NhbGUiOjF9XQ/74c5d7f8b7/AtlasMissionRitual.png"),
            ["astrolabeultimatum"] = new("AtlasMissionUltimatum", "Chaotic Astrolabe", "Astrolabes", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQXRsYXMvQXRsYXNNaXNzaW9uVWx0aW1hdHVtIiwic2NhbGUiOjF9XQ/33f28719ae/AtlasMissionUltimatum.png"),
            ["atlaspassiverefund"] = new("RegretOrb", "Orb of Unmaking", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvUmVncmV0T3JiIiwic2NhbGUiOjF9XQ/beae1b00c7/RegretOrb.png"),
            ["benevolencememorythread"] = new("MemoryIncarnationofDread", "Memory of Reverence", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQXRsYXMvTWVtb3J5SW5jYXJuYXRpb25vZkRyZWFkIiwic2NhbGUiOjF9XQ/66dedce814/MemoryIncarnationofDread.png"),
            ["breachupgradeuniquegeneral"] = new("CoreBreachCurrency", "Flesh of Xesht", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ2hheXVsYS9Db3JlQnJlYWNoQ3VycmVuY3kiLCJzY2FsZSI6MX1d/32fda5c220/CoreBreachCurrency.png"),
            ["conflictorb"] = new("ConflictOrbRank1", "Orb of Conflict", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ29uZmxpY3RPcmJSYW5rMSIsInNjYWxlIjoxfV0/7e02c990fc/ConflictOrbRank1.png"),
            ["corrupt"] = new("CurrencyVaal", "Vaal Orb", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ3VycmVuY3lWYWFsIiwic2NhbGUiOjF9XQ/593fe2e22e/CurrencyVaal.png"),
            ["deepwaterabysscurrency"] = new("Merrick's Ducat", "Merrick's Ducat", "Ducats", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVlcHdhdGVyL0R1Y2F0QWJ5c3NhbCIsInNjYWxlIjoxfV0/fba53bdbf2/DucatAbyssal.png"),
            ["eldritchaddmodtorare"] = new("EldritchExaltedOrb", "Eldritch Exalted Orb", "Eldritch Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRWxkcml0Y2hFeGFsdGVkT3JiIiwic2NhbGUiOjF9XQ/2da131e652/EldritchExaltedOrb.png"),
            ["eldritchember1"] = new("CleansingFireOrbRank1", "Lesser Eldritch Ember", "Eldritch Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ2xlYW5zaW5nRmlyZU9yYlJhbmsxIiwic2NhbGUiOjF9XQ/c7df0e0316/CleansingFireOrbRank1.png"),
            ["eldritchember2"] = new("CleansingFireOrbRank2", "Greater Eldritch Ember", "Eldritch Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ2xlYW5zaW5nRmlyZU9yYlJhbmsyIiwic2NhbGUiOjF9XQ/698817b93d/CleansingFireOrbRank2.png"),
            ["eldritchember3"] = new("CleansingFireOrbRank3", "Grand Eldritch Ember", "Eldritch Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ2xlYW5zaW5nRmlyZU9yYlJhbmszIiwic2NhbGUiOjF9XQ/0486f1ac82/CleansingFireOrbRank3.png"),
            ["eldritchember4"] = new("CleansingFireOrbRank4", "Exceptional Eldritch Ember", "Eldritch Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ2xlYW5zaW5nRmlyZU9yYlJhbms0Iiwic2NhbGUiOjF9XQ/c2c828fa16/CleansingFireOrbRank4.png"),
            ["eldritchichor1"] = new("TangleOrbRank1", "Lesser Eldritch Ichor", "Eldritch Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvVGFuZ2xlT3JiUmFuazEiLCJzY2FsZSI6MX1d/70e5e53590/TangleOrbRank1.png"),
            ["eldritchichor2"] = new("TangleOrbRank2", "Greater Eldritch Ichor", "Eldritch Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvVGFuZ2xlT3JiUmFuazIiLCJzY2FsZSI6MX1d/689d1897c7/TangleOrbRank2.png"),
            ["eldritchichor3"] = new("TangleOrbRank3", "Grand Eldritch Ichor", "Eldritch Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvVGFuZ2xlT3JiUmFuazMiLCJzY2FsZSI6MX1d/199f3b36f3/TangleOrbRank3.png"),
            ["eldritchichor4"] = new("TangleOrbRank4", "Exceptional Eldritch Ichor", "Eldritch Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvVGFuZ2xlT3JiUmFuazQiLCJzY2FsZSI6MX1d/dcf73ecd8e/TangleOrbRank4.png"),
            ["eldritchremovemod"] = new("EldritchAnnulmentOrb", "Eldritch Orb of Annulment", "Eldritch Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRWxkcml0Y2hBbm51bG1lbnRPcmIiLCJzY2FsZSI6MX1d/b58add03eb/EldritchAnnulmentOrb.png"),
            ["eldritchrerollrare"] = new("EldritchChaosOrb", "Eldritch Chaos Orb", "Eldritch Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRWxkcml0Y2hDaGFvc09yYiIsInNjYWxlIjoxfV0/98091fc653/EldritchChaosOrb.png"),
            ["fearmemorythread"] = new("MemoryIncarnationofFear", "Memory of Trauma", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQXRsYXMvTWVtb3J5SW5jYXJuYXRpb25vZkZlYXIiLCJzY2FsZSI6MX1d/2d4b1e2bbc/MemoryIncarnationofFear.png"),
            ["fracturerareshard"] = new("FracturingOrbShard", "Fracturing Shard", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRnJhY3R1cmluZ09yYlNoYXJkIiwic2NhbGUiOjF9XQ/34fdc6a813/FracturingOrbShard.png"),
            ["harvestseedblue"] = new("PrimalLifeforce", "Primal Crystallised Lifeforce", "Lifeforce", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvSGFydmVzdC9QcmltYWxMaWZlZm9yY2UiLCJzY2FsZSI6MX1d/c498cdfd7f/PrimalLifeforce.png"),
            ["harvestseedboss"] = new("SacredLifeforce", "Sacred Crystallised Lifeforce", "Lifeforce", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvSGFydmVzdC9TYWNyZWRMaWZlZm9yY2UiLCJzY2FsZSI6MX1d/edfba3c893/SacredLifeforce.png"),
            ["harvestseedfaridun"] = new("FaridunLifeforce", "Crystallised Rancour", "Lifeforce", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvSGFydmVzdC9GYXJpZHVuTGlmZWZvcmNlIiwic2NhbGUiOjF9XQ/8852b4c459/FaridunLifeforce.png"),
            ["harvestseedgreen"] = new("VividLifeforce", "Vivid Crystallised Lifeforce", "Lifeforce", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvSGFydmVzdC9WaXZpZExpZmVmb3JjZSIsInNjYWxlIjoxfV0/a355b8a5a2/VividLifeforce.png"),
            ["harvestseedred"] = new("WildLifeforce", "Wild Crystallised Lifeforce", "Lifeforce", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvSGFydmVzdC9XaWxkTGlmZWZvcmNlIiwic2NhbGUiOjF9XQ/e3d0b372b0/WildLifeforce.png"),
            ["heistarmourenchant"] = new("DivineEnchantWeaponCurrency", "Tailoring Orb", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGl2aW5lRW5jaGFudFdlYXBvbkN1cnJlbmN5Iiwic2NhbGUiOjF9XQ/d417654a23/DivineEnchantWeaponCurrency.png"),
            ["heistweaponenchant"] = new("DivineEnchantBodyArmourCurrency", "Tempering Orb", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGl2aW5lRW5jaGFudEJvZHlBcm1vdXJDdXJyZW5jeSIsInNjYWxlIjoxfV0/37681eda1c/DivineEnchantBodyArmourCurrency.png"),
            ["hellscapeaddmodtorare"] = new("HellscapeExaltedOrb", "Tainted Exalted Orb", "Tainted Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvSGVsbHNjYXBlL0hlbGxzY2FwZUV4YWx0ZWRPcmIiLCJzY2FsZSI6MX1d/68a0ea3020/HellscapeExaltedOrb.png"),
            ["hellscapearmourquality"] = new("HellscapeArmourersScrap", "Tainted Armourer's Scrap", "Tainted Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvSGVsbHNjYXBlL0hlbGxzY2FwZUFybW91cmVyc1NjcmFwIiwic2NhbGUiOjF9XQ/9ee0a10625/HellscapeArmourersScrap.png"),
            ["hellscapererollrare"] = new("HellscapeChaosOrb", "Tainted Chaos Orb", "Tainted Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvSGVsbHNjYXBlL0hlbGxzY2FwZUNoYW9zT3JiIiwic2NhbGUiOjF9XQ/64d1f4db99/HellscapeChaosOrb.png"),
            ["hellscapererollsocketcolours"] = new("HellscapeChromaticOrb", "Tainted Chromatic Orb", "Tainted Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvSGVsbHNjYXBlL0hlbGxzY2FwZUNocm9tYXRpY09yYiIsInNjYWxlIjoxfV0/702d29c7ab/HellscapeChromaticOrb.png"),
            ["hellscapererollsocketlinks"] = new("HellscapeOrbOfFusing", "Tainted Orb of Fusing", "Tainted Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvSGVsbHNjYXBlL0hlbGxzY2FwZU9yYk9mRnVzaW5nIiwic2NhbGUiOjF9XQ/845f3c20ed/HellscapeOrbOfFusing.png"),
            ["hellscapererollsocketnumbers"] = new("HellscapeJewellersOrb", "Tainted Jeweller's Orb", "Tainted Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvSGVsbHNjYXBlL0hlbGxzY2FwZUpld2VsbGVyc09yYiIsInNjYWxlIjoxfV0/f146c29db2/HellscapeJewellersOrb.png"),
            ["hellscapeupgradetounique"] = new("HellscapeMythicOrb", "Tainted Mythic Orb", "Tainted Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvSGVsbHNjYXBlL0hlbGxzY2FwZU15dGhpY09yYiIsInNjYWxlIjoxfV0/72ba97d1a8/HellscapeMythicOrb.png"),
            ["hellscapeweaponquality"] = new("HellscapeBlacksmithWhetstone", "Tainted Blacksmith's Whetstone", "Tainted Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvSGVsbHNjYXBlL0hlbGxzY2FwZUJsYWNrc21pdGhXaGV0c3RvbmUiLCJzY2FsZSI6MX1d/0309648ccb/HellscapeBlacksmithWhetstone.png"),
            ["ignorancememorythread"] = new("MemoryIncarnationofNeglect", "Memory of Loneliness", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQXRsYXMvTWVtb3J5SW5jYXJuYXRpb25vZk5lZ2xlY3QiLCJzY2FsZSI6MX1d/788219c481/MemoryIncarnationofNeglect.png"),
            ["jewelleryqualityattack"] = new("AbrasiveCatalyst", "Abrasive Catalyst", "Catalysts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ2F0YWx5c3RzL0FicmFzaXZlQ2F0YWx5c3QiLCJzY2FsZSI6MX1d/aca49c3cc0/AbrasiveCatalyst.png"),
            ["jewelleryqualityattribute"] = new("IntrinsicCatalyst", "Intrinsic Catalyst", "Catalysts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ2F0YWx5c3RzL0ludHJpbnNpY0NhdGFseXN0Iiwic2NhbGUiOjF9XQ/cea67fbce2/IntrinsicCatalyst.png"),
            ["jewelleryqualitycaster"] = new("ImbuedCatalyst", "Imbued Catalyst", "Catalysts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ2F0YWx5c3RzL0ltYnVlZENhdGFseXN0Iiwic2NhbGUiOjF9XQ/cce071aa45/ImbuedCatalyst.png"),
            ["jewelleryqualitycritical"] = new("CriticalModifierCatalyst", "Unstable Catalyst", "Catalysts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ2F0YWx5c3RzL0NyaXRpY2FsTW9kaWZpZXJDYXRhbHlzdCIsInNjYWxlIjoxfV0/eebe548a38/CriticalModifierCatalyst.png"),
            ["jewelleryqualitydefense"] = new("TemperingCatalyst", "Tempering Catalyst", "Catalysts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ2F0YWx5c3RzL1RlbXBlcmluZ0NhdGFseXN0Iiwic2NhbGUiOjF9XQ/6bf69c356e/TemperingCatalyst.png"),
            ["jewelleryqualityelemental"] = new("TurbulentCatalyst", "Turbulent Catalyst", "Catalysts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ2F0YWx5c3RzL1R1cmJ1bGVudENhdGFseXN0Iiwic2NhbGUiOjF9XQ/1f49d03e58/TurbulentCatalyst.png"),
            ["jewelleryqualityphysicalchaos"] = new("ChaosPhysicalCatalyst", "Noxious Catalyst", "Catalysts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ2F0YWx5c3RzL0NoYW9zUGh5c2ljYWxDYXRhbHlzdCIsInNjYWxlIjoxfV0/2b886f8343/ChaosPhysicalCatalyst.png"),
            ["jewelleryqualityprefix"] = new("QualityPrefixCatalyst", "Sinistral Catalyst", "Catalysts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ2F0YWx5c3RzL1F1YWxpdHlQcmVmaXhDYXRhbHlzdCIsInNjYWxlIjoxfV0/0a6b5dfbf8/QualityPrefixCatalyst.png"),
            ["jewelleryqualityresistance"] = new("PrismaticCatalyst", "Prismatic Catalyst", "Catalysts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ2F0YWx5c3RzL1ByaXNtYXRpY0NhdGFseXN0Iiwic2NhbGUiOjF9XQ/1e725fd26d/PrismaticCatalyst.png"),
            ["jewelleryqualityresource"] = new("FertileCatalyst", "Fertile Catalyst", "Catalysts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ2F0YWx5c3RzL0ZlcnRpbGVDYXRhbHlzdCIsInNjYWxlIjoxfV0/74603722ac/FertileCatalyst.png"),
            ["jewelleryqualityspeed"] = new("SpeedModifierCatalyst", "Accelerating Catalyst", "Catalysts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ2F0YWx5c3RzL1NwZWVkTW9kaWZpZXJDYXRhbHlzdCIsInNjYWxlIjoxfV0/6493f34e78/SpeedModifierCatalyst.png"),
            ["jewelleryqualitysuffix"] = new("QualitySuffixCatalyst", "Dextral Catalyst", "Catalysts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ2F0YWx5c3RzL1F1YWxpdHlTdWZmaXhDYXRhbHlzdCIsInNjYWxlIjoxfV0/e38f82e21d/QualitySuffixCatalyst.png"),
            ["jewelleryqualityvaal"] = new("TaintedCatalyst", "Tainted Catalyst", "Catalysts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ2F0YWx5c3RzL1RhaW50ZWRDYXRhbHlzdCIsInNjYWxlIjoxfV0/5ce364bd70/TaintedCatalyst.png"),
            ["legioncocoonbodyarmour"] = new("MarakethEnshroudingCrystal", "Maraketh Enshrouding Crystal", "Enshrouding Crystals", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvTGVnaW9uL01hcmFrZXRoRW5zaHJvdWRpbmdDcnlzdGFsIiwic2NhbGUiOjF9XQ/99a72ff6c4/MarakethEnshroudingCrystal.png"),
            ["legioncocoonboots"] = new("ImperialEnshroudingCrystal", "Imperial Enshrouding Crystal", "Enshrouding Crystals", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvTGVnaW9uL0ltcGVyaWFsRW5zaHJvdWRpbmdDcnlzdGFsIiwic2NhbGUiOjF9XQ/4cff71674a/ImperialEnshroudingCrystal.png"),
            ["legioncocoongloves"] = new("KaruiEnshroudingCrystal", "Karui Enshrouding Crystal", "Enshrouding Crystals", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvTGVnaW9uL0thcnVpRW5zaHJvdWRpbmdDcnlzdGFsIiwic2NhbGUiOjF9XQ/38f2c4415b/KaruiEnshroudingCrystal.png"),
            ["legioncocoonhelmet"] = new("VaalEnshroudingCrystal", "Vaal Enshrouding Crystal", "Enshrouding Crystals", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvTGVnaW9uL1ZhYWxFbnNocm91ZGluZ0NyeXN0YWwiLCJzY2FsZSI6MX1d/f720c31594/VaalEnshroudingCrystal.png"),
            ["legioncocoonquiver"] = new("AfarudEnshroudingCrystal", "Afarud Enshrouding Crystal", "Enshrouding Crystals", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvTGVnaW9uL0FmYXJ1ZEVuc2hyb3VkaW5nQ3J5c3RhbCIsInNjYWxlIjoxfV0/6e040b24a0/AfarudEnshroudingCrystal.png"),
            ["legioncocoonshield"] = new("TemplarEnshroudingCrystal", "Templar Enshrouding Crystal", "Enshrouding Crystals", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvTGVnaW9uL1RlbXBsYXJFbnNocm91ZGluZ0NyeXN0YWwiLCJzY2FsZSI6MX1d/bed89fe6b1/TemplarEnshroudingCrystal.png"),
            ["legioneternalempireshard"] = new("EternalEmpireShard", "Timeless Eternal Empire Splinter", "Splinters", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9FdGVybmFsRW1waXJlU2hhcmQiLCJzY2FsZSI6MX1d/f404e7925c/EternalEmpireShard.png"),
            ["legionkaruishard"] = new("KaruiShard", "Timeless Karui Splinter", "Splinters", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9LYXJ1aVNoYXJkIiwic2NhbGUiOjF9XQ/dd21055148/KaruiShard.png"),
            ["legionmarakethshard"] = new("MarakethShard", "Timeless Maraketh Splinter", "Splinters", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9NYXJha2V0aFNoYXJkIiwic2NhbGUiOjF9XQ/04ec0d80fe/MarakethShard.png"),
            ["legiontemplarshard"] = new("TemplarShard", "Timeless Templar Splinter", "Splinters", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9UZW1wbGFyU2hhcmQiLCJzY2FsZSI6MX1d/fd3d766dd5/TemplarShard.png"),
            ["legionvaalshard"] = new("VaalShard", "Timeless Vaal Splinter", "Splinters", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9WYWFsU2hhcmQiLCJzY2FsZSI6MX1d/6b356215ac/VaalShard.png"),
            ["mapquality"] = new("CurrencyMapQuality", "Cartographer's Chisel", "Chisels", ""),
            ["mapqualitycurrency"] = new("MavenChisel4", "Maven's Chisel of Avarice", "Chisels", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvTWF2ZW5DaGlzZWw0Iiwic2NhbGUiOjF9XQ/d878502dc7/MavenChisel4.png"),
            ["mapqualitypacksize"] = new("MavenChisel2", "Maven's Chisel of Proliferation", "Chisels", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvTWF2ZW5DaGlzZWwyIiwic2NhbGUiOjF9XQ/bb82bb4150/MavenChisel2.png"),
            ["mapqualityrarity"] = new("MavenChisel1", "Maven's Chisel of Procurement", "Chisels", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvTWF2ZW5DaGlzZWwxIiwic2NhbGUiOjF9XQ/a21d7d73da/MavenChisel1.png"),
            ["morezanainfluenceditems"] = new("ZanaPinnacleOrb3", "Orb of Intention", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2VjcmV0c29mdGhlQXRsYXMvWmFuYVBpbm5hY2xlT3JiMyIsInNjYWxlIjoxfV0/50ef504807/ZanaPinnacleOrb3.png"),
            // Faustus labels these oil metadata rows as Currency; catalog-backed names place them in Oils.
            ["mushrune1"] = new("ClearOil", "Clear Oil", "Oils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvT2lscy9DbGVhck9pbCIsInNjYWxlIjoxfV0/0a7f30cc3b/ClearOil.png"),
            ["mushrune10"] = new("OpalescentOil", "Opalescent Oil", "Oils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvT2lscy9PcGFsZXNjZW50T2lsIiwic2NhbGUiOjF9XQ/abd419a154/OpalescentOil.png"),
            ["mushrune11"] = new("SilverOil", "Silver Oil", "Oils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvT2lscy9TaWx2ZXJPaWwiLCJzY2FsZSI6MX1d/d6ad829c2f/SilverOil.png"),
            ["mushrune12"] = new("GoldenOil", "Golden Oil", "Oils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvT2lscy9Hb2xkZW5PaWwiLCJzY2FsZSI6MX1d/263a5d73da/GoldenOil.png"),
            ["mushrune2"] = new("SepiaOil", "Sepia Oil", "Oils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvT2lscy9TZXBpYU9pbCIsInNjYWxlIjoxfV0/9114927bcc/SepiaOil.png"),
            ["mushrune3"] = new("AmberOil", "Amber Oil", "Oils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvT2lscy9BbWJlck9pbCIsInNjYWxlIjoxfV0/bd5ce1adfa/AmberOil.png"),
            ["mushrune4"] = new("VerdantOil", "Verdant Oil", "Oils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvT2lscy9WZXJkYW50T2lsIiwic2NhbGUiOjF9XQ/efeac217c1/VerdantOil.png"),
            ["mushrune5"] = new("TealOil", "Teal Oil", "Oils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvT2lscy9UZWFsT2lsIiwic2NhbGUiOjF9XQ/d90d65a90b/TealOil.png"),
            ["mushrune6"] = new("AzureOil", "Azure Oil", "Oils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvT2lscy9BenVyZU9pbCIsInNjYWxlIjoxfV0/a68235e8e8/AzureOil.png"),
            ["mushrune6b"] = new("IndigoOil", "Indigo Oil", "Oils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvT2lscy9JbmRpZ29PaWwiLCJzY2FsZSI6MX1d/d11c298ca8/IndigoOil.png"),
            ["mushrune7"] = new("VioletOil", "Violet Oil", "Oils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvT2lscy9WaW9sZXRPaWwiLCJzY2FsZSI6MX1d/76c3dc06f8/VioletOil.png"),
            ["mushrune8"] = new("CrimsonOil", "Crimson Oil", "Oils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvT2lscy9Dcmltc29uT2lsIiwic2NhbGUiOjF9XQ/5e5f62ac0e/CrimsonOil.png"),
            ["mushrune9"] = new("BlackOil", "Black Oil", "Oils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvT2lscy9CbGFja09pbCIsInNjYWxlIjoxfV0/ce6830b309/BlackOil.png"),
            ["mushrunecorrupt"] = new("VaalOil", "Tainted Oil", "Oils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvT2lscy9WYWFsT2lsIiwic2NhbGUiOjF9XQ/ac4ceb0430/VaalOil.png"),
            ["mushrunemirror"] = new("MirrorOil", "Reflective Oil", "Oils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvT2lscy9NaXJyb3JPaWwiLCJzY2FsZSI6MX1d/eca4a49588/MirrorOil.png"),
            ["mutatedaddmodtomagic"] = new("FoulbornAugmentation", "Foulborn Orb of Augmentation", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ2hheXVsYS9Gb3VsYm9ybkF1Z21lbnRhdGlvbiIsInNjYWxlIjoxfV0/44a866f879/FoulbornAugmentation.png"),
            ["mutatedaddmodtorare"] = new("FoulbornExalted", "Foulborn Exalted Orb", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ2hheXVsYS9Gb3VsYm9ybkV4YWx0ZWQiLCJzY2FsZSI6MX1d/e2146eb9af/FoulbornExalted.png"),
            ["mutatedupgrademagictorare"] = new("FoulbornRegal", "Foulborn Regal Orb", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ2hheXVsYS9Gb3VsYm9yblJlZ2FsIiwic2NhbGUiOjF9XQ/9226ef718f/FoulbornRegal.png"),
            ["passiverefund"] = new("CurrencyPassiveSkillRefund", "Orb of Regret", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ3VycmVuY3lQYXNzaXZlU2tpbGxSZWZ1bmQiLCJzY2FsZSI6MX1d/32d499f562/CurrencyPassiveSkillRefund.png"),
            ["refreshbarter"] = new("BarterRefreshCurrency", "Exotic Coinage", "Artifacts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXhwZWRpdGlvbi9CYXJ0ZXJSZWZyZXNoQ3VycmVuY3kiLCJzY2FsZSI6MX1d/0542d74d3c/BarterRefreshCurrency.png"),
            ["refreshdealer"] = new("DealerRefreshCurrency", "Scrap Metal", "Artifacts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXhwZWRpdGlvbi9EZWFsZXJSZWZyZXNoQ3VycmVuY3kiLCJzY2FsZSI6MX1d/7c2be64768/DealerRefreshCurrency.png"),
            ["refreshgambler"] = new("GamblerRefreshCurrency", "Astragali", "Artifacts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXhwZWRpdGlvbi9HYW1ibGVyUmVmcmVzaEN1cnJlbmN5Iiwic2NhbGUiOjF9XQ/ff5640db4c/GamblerRefreshCurrency.png"),
            ["refreshsaga"] = new("DannigRerollCurrency", "Burial Medallion", "Artifacts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXhwZWRpdGlvbi9EYW5uaWdSZXJvbGxDdXJyZW5jeSIsInNjYWxlIjoxfV0/58eed604a2/DannigRerollCurrency.png"),
            ["removezanainfluence"] = new("ZanaPinnacleOrb2", "Orb of Unravelling", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2VjcmV0c29mdGhlQXRsYXMvWmFuYVBpbm5hY2xlT3JiMiIsInNjYWxlIjoxfV0/68c2c8e04c/ZanaPinnacleOrb2.png"),
            ["rerolldefences"] = new("SacredOrb", "Sacred Orb", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2FjcmVkT3JiIiwic2NhbGUiOjF9XQ/0380fd0dba/SacredOrb.png"),
            ["rerollimplicit"] = new("CurrencyImplicitMod", "Blessed Orb", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQ3VycmVuY3lJbXBsaWNpdE1vZCIsInNjYWxlIjoxfV0/48e700cc20/CurrencyImplicitMod.png"),
            ["rerollunique"] = new("Metadata/Items/Currency/CurrencyAncientOrb", "Ancient Orb", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQW5jaWVudE9yYiIsInNjYWxlIjoxfV0/83015d0dc9/AncientOrb.png"),
            ["ritualstone"] = new("Effigy", "Ritual Vessel", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvUml0dWFsL0VmZmlneSIsInNjYWxlIjoxfV0/1686de4490/Effigy.png"),
            ["runegraftailmentredirect"] = new("VillageRune23", "Runegraft of Loyalty", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmUyMyIsInNjYWxlIjoxfV0/b856c79baa/VillageRune23.png"),
            ["runegraftattributeglobaldefences"] = new("VillageRune1", "Runegraft of the Fortress", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmUxIiwic2NhbGUiOjF9XQ/98d663edbd/VillageRune1.png"),
            ["runegraftbootsgloves"] = new("VillageRune3", "Runegraft of the Bound", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmUzIiwic2NhbGUiOjF9XQ/7e7fa2cc52/VillageRune3.png"),
            ["runegraftchainmana"] = new("VillageRune7", "Runegraft of Refraction", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmU3Iiwic2NhbGUiOjF9XQ/953733102b/VillageRune7.png"),
            ["runegraftconnection"] = new("VillageRune29", "Runegraft of Connection", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmUyOSIsInNjYWxlIjoxfV0/741ebd3bc3/VillageRune29.png"),
            ["runegraftconsecratedground"] = new("VillageRune36", "Runegraft of Consecration", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmUzNiIsInNjYWxlIjoxfV0/1e9982bd4b/VillageRune36.png"),
            ["runegraftcooldownrefresh"] = new("VillageRune19", "Runegraft of Time", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmUxOSIsInNjYWxlIjoxfV0/9c1836484c/VillageRune19.png"),
            ["runegraftcritrecoup"] = new("VillageRune22", "Runegraft of Restitching", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmUyMiIsInNjYWxlIjoxfV0/84a974b87d/VillageRune22.png"),
            ["runegraftdamagepersocket"] = new("VillageRune8", "Runegraft of the Jeweller", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmU4Iiwic2NhbGUiOjF9XQ/f5ea7b3aa9/VillageRune8.png"),
            ["runegraftelusive"] = new("VillageRune32", "Runegraft of the Agile", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmUzMiIsInNjYWxlIjoxfV0/20d6340a74/VillageRune32.png"),
            ["runegraftfishing"] = new("VillageRune10", "Runegraft of the Angler", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmUxMCIsInNjYWxlIjoxfV0/7a75e42c42/VillageRune10.png"),
            ["runegraftflatoffhandattacktime"] = new("VillageRune6", "Runegraft of the Sinistral", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmU2Iiwic2NhbGUiOjF9XQ/2eed968220/VillageRune6.png"),
            ["runegraftfortificationbanner"] = new("VillageRune37", "Runegraft of Rallying", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmUzNyIsInNjYWxlIjoxfV0/45985fdb24/VillageRune37.png"),
            ["runegraftlifeflaskrage"] = new("VillageRune34", "Runegraft of Fury", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmUzNCIsInNjYWxlIjoxfV0/c453ece978/VillageRune34.png"),
            ["runegraftlifefrommanaflasks"] = new("VillageRune21", "Runegraft of Quaffing", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmUyMSIsInNjYWxlIjoxfV0/d9dc5f6d05/VillageRune21.png"),
            ["runegraftlowliferestore"] = new("VillageRune5", "Runegraft of the River", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmU1Iiwic2NhbGUiOjF9XQ/239b52bb4d/VillageRune5.png"),
            ["runegraftmatchedattackdamage"] = new("VillageRune4", "Runegraft of the Combatant", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmU0Iiwic2NhbGUiOjF9XQ/81bdd89a32/VillageRune4.png"),
            ["runegraftnovamarkedtarget"] = new("VillageRune25", "Runegraft of the Novamark", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmUyNSIsInNjYWxlIjoxfV0/fb0f9a5935/VillageRune25.png"),
            ["runegraftpoisonconversion"] = new("VillageRune33", "Runegraft of Rotblood", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmUzMyIsInNjYWxlIjoxfV0/57870db175/VillageRune33.png"),
            ["runegraftrandomcurse"] = new("VillageRune15", "Runegraft of Blasphemy", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmUxNSIsInNjYWxlIjoxfV0/a2bc8d267f/VillageRune15.png"),
            ["runegraftresurgence"] = new("VillageRune31", "Runegraft of Resurgence", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmUzMSIsInNjYWxlIjoxfV0/fd0ff25805/VillageRune31.png"),
            ["runegraftsouls"] = new("VillageRune12", "Runegraft of the Soulwick", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmUxMiIsInNjYWxlIjoxfV0/6a9ec770d5/VillageRune12.png"),
            ["runegraftspellbound"] = new("VillageRune26", "Runegraft of the Spellbound", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmUyNiIsInNjYWxlIjoxfV0/e19a7e066a/VillageRune26.png"),
            ["runegraftspelllifecost"] = new("VillageRune24", "Runegraft of the Witchmark", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmUyNCIsInNjYWxlIjoxfV0/b83d8d141d/VillageRune24.png"),
            ["runegraftsuffering"] = new("VillageRune27", "Runegraft of Suffering", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmUyNyIsInNjYWxlIjoxfV0/4095f212ff/VillageRune27.png"),
            ["runegraftsupportlevels"] = new("VillageRune14", "Runegraft of Gemcraft", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmUxNCIsInNjYWxlIjoxfV0/6288329dc0/VillageRune14.png"),
            ["runegrafttinctures"] = new("VillageRune30", "Runegraft of the Imbued", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmUzMCIsInNjYWxlIjoxfV0/63d0c522fb/VillageRune30.png"),
            ["runegrafttreacherousauras"] = new("VillageRune20", "Runegraft of Treachery", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmUyMCIsInNjYWxlIjoxfV0/6f462c33f6/VillageRune20.png"),
            ["runegraftunexciting"] = new("VillageRune2", "Runegraft of Stability", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmUyIiwic2NhbGUiOjF9XQ/c0bfc39082/VillageRune2.png"),
            ["runegraftwarcryspeed"] = new("VillageRune13", "Runegraft of Bellows", "Runegrafts", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU2V0dGxlcnMvVmlsbGFnZVJ1bmUxMyIsInNjYWxlIjoxfV0/0cbbd105c0/VillageRune13.png"),
            ["stackedexalt"] = new("PrimordialExaltedOrb", "Primordial Exalted Orb", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU3Ryb25naG9sZHMvUHJpbW9yZGlhbEV4YWx0ZWRPcmIiLCJzY2FsZSI6MX1d/e885112ad7/PrimordialExaltedOrb.png"),
            ["upgradeinfluencemod"] = new("MavenOrb", "Orb of Dominance", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvTWF2ZW5PcmIiLCJzY2FsZSI6MX1d/f307d80bfd/MavenOrb.png"),
            ["valdopuzzlebox"] = new("ValdosPuzzleBox", "Valdo's Puzzle Box", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvVmFsZG9zUHV6emxlQm94Iiwic2NhbGUiOjF9XQ/bed9b1b28b/ValdosPuzzleBox.png"),
            ["wishsupportgem"] = new("SoulCoreGeneric", "Soul Core of Instability", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU291bGNvcmVzL1NvdWxDb3JlR2VuZXJpYyIsInNjYWxlIjoxfV0/df392887b5/SoulCoreGeneric.png"),
            ["wishsupportgemblue"] = new("SoulCoreGenericIntelligence", "Soul Core of Intellect", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU291bGNvcmVzL1NvdWxDb3JlR2VuZXJpY0ludGVsbGlnZW5jZSIsInNjYWxlIjoxfV0/34f9cc2429/SoulCoreGenericIntelligence.png"),
            ["wishsupportgemgreen"] = new("SoulCoreGenericDexterity", "Soul Core of Finesse", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU291bGNvcmVzL1NvdWxDb3JlR2VuZXJpY0RleHRlcml0eSIsInNjYWxlIjoxfV0/2729235e41/SoulCoreGenericDexterity.png"),
            ["wishsupportgemred"] = new("SoulCoreGenericStrength", "Soul Core of Might", "Currency", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvU291bGNvcmVzL1NvdWxDb3JlR2VuZXJpY1N0cmVuZ3RoIiwic2NhbGUiOjF9XQ/ec0c904c58/SoulCoreGenericStrength.png"),
            ["afflictionorbdivinationcards"] = new("DeliriumOrbDivinationCards", "Diviner's Delirium Orb", "Divination Cards", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsaXJpdW0vRGVsaXJpdW1PcmJEaXZpbmF0aW9uQ2FyZHMiLCJzY2FsZSI6MX1d/9ab37abc47/DeliriumOrbDivinationCards.png"),
            ["mapqualitydivinationcards"] = new("MavenChisel5", "Maven's Chisel of Divination", "Chisels", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvTWF2ZW5DaGlzZWw1Iiwic2NhbGUiOjF9XQ/ff3e7f02eb/MavenChisel5.png"),
            ["afflictionorbessences"] = new("DeliriumOrbEssence", "Whispering Delirium Orb", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsaXJpdW0vRGVsaXJpdW1PcmJFc3NlbmNlIiwic2NhbGUiOjF9XQ/e9f784c467/DeliriumOrbEssence.png"),
            ["anger1"] = new("Anger2", "Muttering Essence of Anger", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9BbmdlcjIiLCJzY2FsZSI6MX1d/3963f7ecaf/Anger2.png"),
            ["anger2"] = new("Anger3", "Weeping Essence of Anger", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9BbmdlcjMiLCJzY2FsZSI6MX1d/d873f23914/Anger3.png"),
            ["anger3"] = new("Anger4", "Wailing Essence of Anger", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9BbmdlcjQiLCJzY2FsZSI6MX1d/193cf26944/Anger4.png"),
            ["anger4"] = new("Anger5", "Screaming Essence of Anger", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9BbmdlcjUiLCJzY2FsZSI6MX1d/495b51bb22/Anger5.png"),
            ["anger5"] = new("Anger6", "Shrieking Essence of Anger", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9BbmdlcjYiLCJzY2FsZSI6MX1d/e3c71c9c4d/Anger6.png"),
            ["anger6"] = new("Anger7", "Deafening Essence of Anger", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9BbmdlcjciLCJzY2FsZSI6MX1d/4af31038e6/Anger7.png"),
            ["anguish2"] = new("Anguish5", "Screaming Essence of Anguish", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9Bbmd1aXNoNSIsInNjYWxlIjoxfV0/f1577676f8/Anguish5.png"),
            ["anguish3"] = new("Anguish6", "Shrieking Essence of Anguish", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9Bbmd1aXNoNiIsInNjYWxlIjoxfV0/080db712a7/Anguish6.png"),
            ["anguish4"] = new("Anguish7", "Deafening Essence of Anguish", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9Bbmd1aXNoNyIsInNjYWxlIjoxfV0/b7bb2fa059/Anguish7.png"),
            ["delirium1"] = new("Madness1", "Essence of Delirium", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9NYWRuZXNzMSIsInNjYWxlIjoxfV0/e7a9b32a18/Madness1.png"),
            ["doubt1"] = new("Doubt3", "Weeping Essence of Doubt", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9Eb3VidDMiLCJzY2FsZSI6MX1d/f4e471aadd/Doubt3.png"),
            ["doubt2"] = new("Doubt4", "Wailing Essence of Doubt", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9Eb3VidDQiLCJzY2FsZSI6MX1d/b9bda2f648/Doubt4.png"),
            ["doubt3"] = new("Doubt5", "Screaming Essence of Doubt", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9Eb3VidDUiLCJzY2FsZSI6MX1d/3411e349a4/Doubt5.png"),
            ["doubt4"] = new("Doubt6", "Shrieking Essence of Doubt", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9Eb3VidDYiLCJzY2FsZSI6MX1d/6972865109/Doubt6.png"),
            ["doubt5"] = new("Doubt7", "Deafening Essence of Doubt", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9Eb3VidDciLCJzY2FsZSI6MX1d/663b299868/Doubt7.png"),
            ["dread1"] = new("Dread5", "Screaming Essence of Dread", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9EcmVhZDUiLCJzY2FsZSI6MX1d/089502a0ef/Dread5.png"),
            ["dread2"] = new("Dread6", "Shrieking Essence of Dread", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9EcmVhZDYiLCJzY2FsZSI6MX1d/7a5c6cc4be/Dread6.png"),
            ["dread3"] = new("Dread7", "Deafening Essence of Dread", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9EcmVhZDciLCJzY2FsZSI6MX1d/5f5d022b78/Dread7.png"),
            ["envy1"] = new("Envy5", "Screaming Essence of Envy", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9FbnZ5NSIsInNjYWxlIjoxfV0/19657c80a1/Envy5.png"),
            ["envy2"] = new("Envy6", "Shrieking Essence of Envy", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9FbnZ5NiIsInNjYWxlIjoxfV0/58075e71ff/Envy6.png"),
            ["envy3"] = new("Envy7", "Deafening Essence of Envy", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9FbnZ5NyIsInNjYWxlIjoxfV0/83c7610bca/Envy7.png"),
            ["faridun1"] = new("EssenceofDesolation", "Essence of Desolation", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9Fc3NlbmNlb2ZEZXNvbGF0aW9uIiwic2NhbGUiOjF9XQ/bda84af9e1/EssenceofDesolation.png"),
            ["fear1"] = new("Fear2", "Muttering Essence of Fear", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9GZWFyMiIsInNjYWxlIjoxfV0/e65af458a0/Fear2.png"),
            ["fear2"] = new("Fear3", "Weeping Essence of Fear", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9GZWFyMyIsInNjYWxlIjoxfV0/9d1b4909f4/Fear3.png"),
            ["fear3"] = new("Fear4", "Wailing Essence of Fear", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9GZWFyNCIsInNjYWxlIjoxfV0/f5a9ea67a9/Fear4.png"),
            ["fear4"] = new("Fear5", "Screaming Essence of Fear", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9GZWFyNSIsInNjYWxlIjoxfV0/1032005927/Fear5.png"),
            ["fear5"] = new("Fear6", "Shrieking Essence of Fear", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9GZWFyNiIsInNjYWxlIjoxfV0/f5a1ac133b/Fear6.png"),
            ["fear6"] = new("Fear7", "Deafening Essence of Fear", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9GZWFyNyIsInNjYWxlIjoxfV0/0b0dcd4320/Fear7.png"),
            ["hysteria1"] = new("Terror1", "Essence of Hysteria", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9UZXJyb3IxIiwic2NhbGUiOjF9XQ/10ab1f6037/Terror1.png"),
            ["loathing1"] = new("Loathing4", "Wailing Essence of Loathing", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9Mb2F0aGluZzQiLCJzY2FsZSI6MX1d/77278edd37/Loathing4.png"),
            ["loathing2"] = new("Loathing5", "Screaming Essence of Loathing", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9Mb2F0aGluZzUiLCJzY2FsZSI6MX1d/b72c845694/Loathing5.png"),
            ["loathing3"] = new("Loathing6", "Shrieking Essence of Loathing", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9Mb2F0aGluZzYiLCJzY2FsZSI6MX1d/7ffe10ffb7/Loathing6.png"),
            ["loathing4"] = new("Loathing7", "Deafening Essence of Loathing", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9Mb2F0aGluZzciLCJzY2FsZSI6MX1d/67a47325e8/Loathing7.png"),
            ["misery1"] = new("Misery5", "Screaming Essence of Misery", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9NaXNlcnk1Iiwic2NhbGUiOjF9XQ/f9d69650b9/Misery5.png"),
            ["misery2"] = new("Misery6", "Shrieking Essence of Misery", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9NaXNlcnk2Iiwic2NhbGUiOjF9XQ/00f76e01d2/Misery6.png"),
            ["misery3"] = new("Misery7", "Deafening Essence of Misery", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9NaXNlcnk3Iiwic2NhbGUiOjF9XQ/a86e9a3359/Misery7.png"),
            ["rage2"] = new("Rage4", "Wailing Essence of Rage", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9SYWdlNCIsInNjYWxlIjoxfV0/c5fa73b85f/Rage4.png"),
            ["rage3"] = new("Rage5", "Screaming Essence of Rage", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9SYWdlNSIsInNjYWxlIjoxfV0/e59a378e12/Rage5.png"),
            ["rage4"] = new("Rage6", "Shrieking Essence of Rage", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9SYWdlNiIsInNjYWxlIjoxfV0/387d05ebf5/Rage6.png"),
            ["rage5"] = new("Rage7", "Deafening Essence of Rage", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9SYWdlNyIsInNjYWxlIjoxfV0/6567f7bb78/Rage7.png"),
            ["scorn1"] = new("Scorn5", "Screaming Essence of Scorn", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9TY29ybjUiLCJzY2FsZSI6MX1d/0325ed7212/Scorn5.png"),
            ["scorn2"] = new("Scorn6", "Shrieking Essence of Scorn", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9TY29ybjYiLCJzY2FsZSI6MX1d/e168e93dcc/Scorn6.png"),
            ["scorn3"] = new("Scorn7", "Deafening Essence of Scorn", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9TY29ybjciLCJzY2FsZSI6MX1d/ac4ec5f480/Scorn7.png"),
            ["sorrow4"] = new("Sorrow5", "Screaming Essence of Sorrow", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9Tb3Jyb3c1Iiwic2NhbGUiOjF9XQ/c4e14310c9/Sorrow5.png"),
            ["sorrow5"] = new("Sorrow6", "Shrieking Essence of Sorrow", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9Tb3Jyb3c2Iiwic2NhbGUiOjF9XQ/33a6bbf50d/Sorrow6.png"),
            ["sorrow6"] = new("Sorrow7", "Deafening Essence of Sorrow", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9Tb3Jyb3c3Iiwic2NhbGUiOjF9XQ/db24a92da3/Sorrow7.png"),
            ["spite2"] = new("Spite5", "Screaming Essence of Spite", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9TcGl0ZTUiLCJzY2FsZSI6MX1d/5e2c82ccb4/Spite5.png"),
            ["spite3"] = new("Spite6", "Shrieking Essence of Spite", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9TcGl0ZTYiLCJzY2FsZSI6MX1d/4afdf2e61f/Spite6.png"),
            ["spite4"] = new("Spite7", "Deafening Essence of Spite", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9TcGl0ZTciLCJzY2FsZSI6MX1d/c26296fbeb/Spite7.png"),
            ["suffering2"] = new("Suffering4", "Wailing Essence of Suffering", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9TdWZmZXJpbmc0Iiwic2NhbGUiOjF9XQ/98885460cb/Suffering4.png"),
            ["suffering3"] = new("Suffering5", "Screaming Essence of Suffering", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9TdWZmZXJpbmc1Iiwic2NhbGUiOjF9XQ/08db350c33/Suffering5.png"),
            ["suffering4"] = new("Suffering6", "Shrieking Essence of Suffering", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9TdWZmZXJpbmc2Iiwic2NhbGUiOjF9XQ/521d87c5a2/Suffering6.png"),
            ["suffering5"] = new("Suffering7", "Deafening Essence of Suffering", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9TdWZmZXJpbmc3Iiwic2NhbGUiOjF9XQ/e48c276341/Suffering7.png"),
            ["torment4"] = new("Torment5", "Screaming Essence of Torment", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9Ub3JtZW50NSIsInNjYWxlIjoxfV0/46f5990204/Torment5.png"),
            ["torment5"] = new("Torment6", "Shrieking Essence of Torment", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9Ub3JtZW50NiIsInNjYWxlIjoxfV0/fba7f2005f/Torment6.png"),
            ["torment6"] = new("Torment7", "Deafening Essence of Torment", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9Ub3JtZW50NyIsInNjYWxlIjoxfV0/4c9779fe15/Torment7.png"),
            ["uber1"] = new("EssenceDelirium", "Essence of Trickery", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9Fc3NlbmNlRGVsaXJpdW0iLCJzY2FsZSI6MX1d/d55a1ae408/EssenceDelirium.png"),
            ["wrath1"] = new("Wrath3", "Weeping Essence of Wrath", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9XcmF0aDMiLCJzY2FsZSI6MX1d/6d2ea95b65/Wrath3.png"),
            ["wrath2"] = new("Wrath4", "Wailing Essence of Wrath", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9XcmF0aDQiLCJzY2FsZSI6MX1d/24ec8dd88b/Wrath4.png"),
            ["wrath3"] = new("Wrath5", "Screaming Essence of Wrath", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9XcmF0aDUiLCJzY2FsZSI6MX1d/47601c9382/Wrath5.png"),
            ["wrath4"] = new("Wrath6", "Shrieking Essence of Wrath", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9XcmF0aDYiLCJzY2FsZSI6MX1d/792a6dca01/Wrath6.png"),
            ["wrath5"] = new("Wrath7", "Deafening Essence of Wrath", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9XcmF0aDciLCJzY2FsZSI6MX1d/c2d8ad83fc/Wrath7.png"),
            ["zeal1"] = new("Zeal4", "Wailing Essence of Zeal", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9aZWFsNCIsInNjYWxlIjoxfV0/a4af1958b7/Zeal4.png"),
            ["zeal2"] = new("Zeal5", "Screaming Essence of Zeal", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9aZWFsNSIsInNjYWxlIjoxfV0/27f4023314/Zeal5.png"),
            ["zeal3"] = new("Zeal6", "Shrieking Essence of Zeal", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9aZWFsNiIsInNjYWxlIjoxfV0/e949dfa6e3/Zeal6.png"),
            ["zeal4"] = new("Zeal7", "Deafening Essence of Zeal", "Essences", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRXNzZW5jZS9aZWFsNyIsInNjYWxlIjoxfV0/27ff3b63ea/Zeal7.png"),
            ["delvecraftingabyss"] = new("AmberEye", "Hollow Fossil", "Fossils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvQW1iZXJFeWUiLCJzY2FsZSI6MX1d/542a2b7b0a/AmberEye.png"),
            ["delvecraftingattackmods"] = new("SerratedFossil", "Serrated Fossil", "Fossils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvU2VycmF0ZWRGb3NzaWwiLCJzY2FsZSI6MX1d/227ff121c8/SerratedFossil.png"),
            ["delvecraftingbleedpoison"] = new("CorrodedFossil", "Corroded Fossil", "Fossils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvQ29ycm9kZWRGb3NzaWwiLCJzY2FsZSI6MX1d/7578bf6bab/CorrodedFossil.png"),
            ["delvecraftingcastermods"] = new("AethericFossil", "Aetheric Fossil", "Fossils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvQWV0aGVyaWNGb3NzaWwiLCJzY2FsZSI6MX1d/4c874e6fa9/AethericFossil.png"),
            ["delvecraftingchaos"] = new("AbberantFossil", "Aberrant Fossil", "Fossils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvQWJiZXJhbnRGb3NzaWwiLCJzY2FsZSI6MX1d/0ebc664beb/AbberantFossil.png"),
            ["delvecraftingcold"] = new("AmberFang", "Frigid Fossil", "Fossils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvQW1iZXJGYW5nIiwic2NhbGUiOjF9XQ/2e63199a3e/AmberFang.png"),
            ["delvecraftingcorruptessence"] = new("GlyphicFossil", "Glyphic Fossil", "Fossils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvR2x5cGhpY0Zvc3NpbCIsInNjYWxlIjoxfV0/3e6fb90b9d/GlyphicFossil.png"),
            ["delvecraftingdefences"] = new("DenseFossil", "Dense Fossil", "Fossils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvRGVuc2VGb3NzaWwiLCJzY2FsZSI6MX1d/ac39aaf3cd/DenseFossil.png"),
            ["delvecraftingelemental"] = new("PrismaticFossil", "Prismatic Fossil", "Fossils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvUHJpc21hdGljRm9zc2lsIiwic2NhbGUiOjF9XQ/af5347946f/PrismaticFossil.png"),
            ["delvecraftingenchant"] = new("EnchantedFossil", "Deft Fossil", "Fossils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvRW5jaGFudGVkRm9zc2lsIiwic2NhbGUiOjF9XQ/299ee9bcb8/EnchantedFossil.png"),
            ["delvecraftingfire"] = new("AmberFireFly", "Scorched Fossil", "Fossils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvQW1iZXJGaXJlRmx5Iiwic2NhbGUiOjF9XQ/0954934026/AmberFireFly.png"),
            ["delvecraftinggemlevel"] = new("FacetedFossil", "Faceted Fossil", "Fossils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvRmFjZXRlZEZvc3NpbCIsInNjYWxlIjoxfV0/473889cafb/FacetedFossil.png"),
            ["delvecraftinglife"] = new("PristineFossil", "Pristine Fossil", "Fossils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvUHJpc3RpbmVGb3NzaWwiLCJzY2FsZSI6MX1d/bc91a1b44b/PristineFossil.png"),
            ["delvecraftinglightning"] = new("MetallicFossil", "Metallic Fossil", "Fossils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvTWV0YWxsaWNGb3NzaWwiLCJzY2FsZSI6MX1d/5a8a5bd1b1/MetallicFossil.png"),
            ["delvecraftingluckymodrolls"] = new("GildedFossil", "Sanctified Fossil", "Fossils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvR2lsZGVkRm9zc2lsIiwic2NhbGUiOjF9XQ/fc2d3fdf51/GildedFossil.png"),
            ["delvecraftingmana"] = new("LucentFossil", "Lucent Fossil", "Fossils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvTHVjZW50Rm9zc2lsIiwic2NhbGUiOjF9XQ/0cf6de72d4/LucentFossil.png"),
            ["delvecraftingminionsauras"] = new("ResonatingFossil", "Bound Fossil", "Fossils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvUmVzb25hdGluZ0Zvc3NpbCIsInNjYWxlIjoxfV0/9db0326ecc/ResonatingFossil.png"),
            ["delvecraftingmirror"] = new("FracturedFossil", "Fractured Fossil", "Fossils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvRnJhY3R1cmVkRm9zc2lsIiwic2NhbGUiOjF9XQ/328d2256ce/FracturedFossil.png"),
            ["delvecraftingphysical"] = new("JaggedFossil", "Jagged Fossil", "Fossils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvSmFnZ2VkRm9zc2lsIiwic2NhbGUiOjF9XQ/ca9c17d7d9/JaggedFossil.png"),
            ["delvecraftingquality"] = new("PerfectFossil", "Opulent Fossil", "Fossils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvUGVyZmVjdEZvc3NpbCIsInNjYWxlIjoxfV0/f9e43ecadb/PerfectFossil.png"),
            ["delvecraftingrandom"] = new("TangledFossil", "Tangled Fossil", "Fossils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvVGFuZ2xlZEZvc3NpbCIsInNjYWxlIjoxfV0/b96bdfe155/TangledFossil.png"),
            ["delvecraftingsellprice"] = new("SanctifiedFossil", "Gilded Fossil", "Fossils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvU2FuY3RpZmllZEZvc3NpbCIsInNjYWxlIjoxfV0/7240f907f2/SanctifiedFossil.png"),
            ["delvecraftingsockets"] = new("EncrustedFossil", "Fundamental Fossil", "Fossils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvRW5jcnVzdGVkRm9zc2lsIiwic2NhbGUiOjF9XQ/17b85500f2/EncrustedFossil.png"),
            ["delvecraftingspeed"] = new("ShudderingFossil", "Shuddering Fossil", "Fossils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvU2h1ZGRlcmluZ0Zvc3NpbCIsInNjYWxlIjoxfV0/ecd4122277/ShudderingFossil.png"),
            ["delvecraftingvaal"] = new("BloodstainedFossil", "Bloodstained Fossil", "Fossils", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvQmxvb2RzdGFpbmVkRm9zc2lsIiwic2NhbGUiOjF9XQ/91236983e9/BloodstainedFossil.png"),
            ["atlasallflamepack"] = new("AllflameAtlas", "Allflame Ember of the Multitude", "Allflame Embers", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvTmVjcm9wb2xpcy9BbGxmbGFtZUF0bGFzIiwic2NhbGUiOjF9XQ/d6b8ab90ac/AllflameAtlas.png"),
            ["betrayalallflamepack"] = new("AllflameBetrayal", "Allflame Ember of Kulemak", "Allflame Embers", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvTmVjcm9wb2xpcy9BbGxmbGFtZUJldHJheWFsIiwic2NhbGUiOjF9XQ/a587ae1050/AllflameBetrayal.png"),
            ["cleansedallflamepack"] = new("AllflameCleansed", "Allflame Ember of the Ethereal", "Allflame Embers", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvTmVjcm9wb2xpcy9BbGxmbGFtZUNsZWFuc2VkIiwic2NhbGUiOjF9XQ/44a42b802a/AllflameCleansed.png"),
            ["cloisterallflamepack"] = new("AllflameCloister", "Allflame Ember of the Cloister", "Allflame Embers", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvTmVjcm9wb2xpcy9BbGxmbGFtZUNsb2lzdGVyIiwic2NhbGUiOjF9XQ/98f5889478/AllflameCloister.png"),
            ["fragmentpantheonflask"] = new("SinFlaskEmpty", "Divine Vessel", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9TaW5GbGFza0VtcHR5Iiwic2NhbGUiOjF9XQ/3a2d49608a/SinFlaskEmpty.png"),
            ["goldallflamepack"] = new("AllflameGold", "Allflame Ember of the Gilded", "Allflame Embers", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvTmVjcm9wb2xpcy9BbGxmbGFtZUdvbGQiLCJzY2FsZSI6MX1d/976f5428d1/AllflameGold.png"),
            ["incursionuberfragment"] = new("UberVaalComplete", "Royal Visage", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9VYmVyVmFhbENvbXBsZXRlIiwic2NhbGUiOjF9XQ/994d9e2821/UberVaalComplete.png"),
            ["meatsackallflamepack"] = new("AllflameMeatsack", "Allflame Ember of Flesh", "Allflame Embers", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvTmVjcm9wb2xpcy9BbGxmbGFtZU1lYXRzYWNrIiwic2NhbGUiOjF9XQ/bf3177e0f2/AllflameMeatsack.png"),
            ["pantheonallflamepack"] = new("AllflamePantheon", "Allflame Ember of the Divine", "Allflame Embers", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvTmVjcm9wb2xpcy9BbGxmbGFtZVBhbnRoZW9uIiwic2NhbGUiOjF9XQ/47e6436654/AllflamePantheon.png"),
            ["propagationallflamepack"] = new("AllflameFungus", "Allflame Ember of Propagation", "Allflame Embers", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvTmVjcm9wb2xpcy9BbGxmbGFtZUZ1bmd1cyIsInNjYWxlIjoxfV0/6395f054e0/AllflameFungus.png"),
            ["resplendenceallflamepack"] = new("AllflameBeetle", "Allflame Ember of Resplendence", "Allflame Embers", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvTmVjcm9wb2xpcy9BbGxmbGFtZUJlZXRsZSIsInNjYWxlIjoxfV0/cf352a5781/AllflameBeetle.png"),
            ["toadallflamepack"] = new("AllflameToad", "Allflame Ember of Toads", "Allflame Embers", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvTmVjcm9wb2xpcy9BbGxmbGFtZVRvYWQiLCJzY2FsZSI6MX1d/ffddb1a1e2/AllflameToad.png"),
            ["wildwoodallflamepack"] = new("AllflameWildwood", "Allflame Ember of the Wildwood", "Allflame Embers", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvTmVjcm9wb2xpcy9BbGxmbGFtZVdpbGR3b29kIiwic2NhbGUiOjF9XQ/5c1042cde7/AllflameWildwood.png"),
            ["ancestralomenonchancemakeunique"] = new("VoodooOmens1Purple", "Omen of Fortune", "Omens", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQXptZXJpL1Zvb2Rvb09tZW5zMVB1cnBsZSIsInNjYWxlIjoxfV0/f7558b6e48/VoodooOmens1Purple.png"),
            ["ancestralomenonchromaticaddwhitesockets"] = new("VoodooOmens4Purple", "Omen of Trichromatism", "Omens", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQXptZXJpL1Zvb2Rvb09tZW5zNFB1cnBsZSIsInNjYWxlIjoxfV0/cc40d87dcb/VoodooOmens4Purple.png"),
            ["ancestralomenoncriticallifeavoiddamage"] = new("VoodooOmens1Yellow", "Omen of Death-dancing", "Omens", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQXptZXJpL1Zvb2Rvb09tZW5zMVllbGxvdyIsInNjYWxlIjoxfV0/cbc6367481/VoodooOmens1Yellow.png"),
            ["ancestralomenoncriticallifegainadrenaline"] = new("VoodooOmens3Yellow", "Omen of Adrenaline", "Omens", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQXptZXJpL1Zvb2Rvb09tZW5zM1llbGxvdyIsInNjYWxlIjoxfV0/3713d430a2/VoodooOmens3Yellow.png"),
            ["ancestralomenoncriticallifegainshadeform"] = new("VoodooOmens4Yellow", "Omen of Death's Door", "Omens", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQXptZXJpL1Zvb2Rvb09tZW5zNFllbGxvdyIsInNjYWxlIjoxfV0/6e22195c5b/VoodooOmens4Yellow.png"),
            ["ancestralomenoncriticalliferecoverflaskcharges"] = new("VoodooOmens2Yellow", "Omen of Refreshment", "Omens", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQXptZXJpL1Zvb2Rvb09tZW5zMlllbGxvdyIsInNjYWxlIjoxfV0/292381414c/VoodooOmens2Yellow.png"),
            ["ancestralomenondeathcreateportal"] = new("VoodooOmens2Blue", "Omen of Return", "Omens", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQXptZXJpL1Zvb2Rvb09tZW5zMkJsdWUiLCJzY2FsZSI6MX1d/bd2fd8bf5b/VoodooOmens2Blue.png"),
            ["ancestralomenondeathpreventexploss"] = new("VoodooOmens1Blue", "Omen of Amelioration", "Omens", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQXptZXJpL1Zvb2Rvb09tZW5zMUJsdWUiLCJzY2FsZSI6MX1d/7af7f24083/VoodooOmens1Blue.png"),
            ["ancestralomenonfusingmakefulllinks"] = new("VoodooOmens3Purple", "Omen of Connections", "Omens", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQXptZXJpL1Zvb2Rvb09tZW5zM1B1cnBsZSIsInNjYWxlIjoxfV0/ef5b7d0a85/VoodooOmens3Purple.png"),
            ["ancestralomenonjewellersmakefullsockets"] = new("VoodooOmens2Purple", "Omen of the Jeweller", "Omens", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQXptZXJpL1Zvb2Rvb09tZW5zMlB1cnBsZSIsInNjYWxlIjoxfV0/220fd7098d/VoodooOmens2Purple.png"),
            ["ancestralomenonlevelingupgainexperiencebuff"] = new("VoodooOmens4Blue", "Omen of Brilliance", "Omens", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQXptZXJpL1Zvb2Rvb09tZW5zNEJsdWUiLCJzY2FsZSI6MX1d/0fb19e3399/VoodooOmens4Blue.png"),
            ["ancestralomenonlevelingupgainsouleater"] = new("VoodooOmens3Blue", "Omen of the Soul Devourer", "Omens", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvQXptZXJpL1Zvb2Rvb09tZW5zM0JsdWUiLCJzY2FsZSI6MX1d/00f28b94e2/VoodooOmens3Blue.png"),
            ["addmodtorarecrusader"] = new("CrusaderOrb", "Crusader's Exalted Orb", "Other", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvSW5mbHVlbmNlIEV4YWx0cy9DcnVzYWRlck9yYiIsInNjYWxlIjoxfV0/8b48230188/CrusaderOrb.png"),
            ["addmodtorarehunter"] = new("BasiliskOrb", "Hunter's Exalted Orb", "Other", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvSW5mbHVlbmNlIEV4YWx0cy9CYXNpbGlza09yYiIsInNjYWxlIjoxfV0/cd2131d564/BasiliskOrb.png"),
            ["addmodtorareredeemer"] = new("EyrieOrb", "Redeemer's Exalted Orb", "Other", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvSW5mbHVlbmNlIEV4YWx0cy9FeXJpZU9yYiIsInNjYWxlIjoxfV0/8ec9b52d65/EyrieOrb.png"),
            ["addmodtorarewarlord"] = new("ConquerorOrb", "Warlord's Exalted Orb", "Other", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvSW5mbHVlbmNlIEV4YWx0cy9Db25xdWVyb3JPcmIiLCJzY2FsZSI6MX1d/57f0d85951/ConquerorOrb.png"),
            ["applyinfluence"] = new("TransferOrb", "Awakener's Orb", "Other", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvVHJhbnNmZXJPcmIiLCJzY2FsZSI6MX1d/f3b1c1566f/TransferOrb.png"),
            ["heistcoin"] = new("HeistCoinCurrency", "Rogue's Marker", "Other", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvSGVpc3QvSGVpc3RDb2luQ3VycmVuY3kiLCJzY2FsZSI6MX1d/335e66630d/HeistCoinCurrency.png"),
            ["afflictionorbscarabs"] = new("DeliriumOrbScarabs", "Threaded Delirium Orb", "Delirium Orbs", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsaXJpdW0vRGVsaXJpdW1PcmJTY2FyYWJzIiwic2NhbGUiOjF9XQ/ca1dcdc38b/DeliriumOrbScarabs.png"),
            ["mapqualityscarabs"] = new("MavenChisel3", "Maven's Chisel of Threads", "Chisels", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvTWF2ZW5DaGlzZWwzIiwic2NhbGUiOjF9XQ/a7a9ac8f01/MavenChisel3.png"),

            ["brequelbosskey"] = new("BossKeyBrequel", "Hivebrain Gland", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9Cb3NzS2V5QnJlcXVlbCIsInNjYWxlIjoxfV0/69f4dc2d20/BossKeyBrequel.png"),
            ["uberbosskeyanger"] = new("UberBossKeyIncarnationOfFear", "Traumatic Fragment", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9VYmVyQm9zc0tleUluY2FybmF0aW9uT2ZGZWFyIiwic2NhbGUiOjF9XQ/cae043624e/UberBossKeyIncarnationOfFear.png"),
            ["uberbosskeybenevolence"] = new("UberBossKeyIncarnationOfDread", "Reverent Fragment", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9VYmVyQm9zc0tleUluY2FybmF0aW9uT2ZEcmVhZCIsInNjYWxlIjoxfV0/76b7ac3faa/UberBossKeyIncarnationOfDread.png"),
            ["uberbosskeyeater"] = new("UberBossKeyEaterOfWorlds", "Devouring Fragment", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9VYmVyQm9zc0tleUVhdGVyT2ZXb3JsZHMiLCJzY2FsZSI6MX1d/6022aa0897/UberBossKeyEaterOfWorlds.png"),
            ["uberbosskeyexarch"] = new("UberBossKeySearingExarch", "Blazing Fragment", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9VYmVyQm9zc0tleVNlYXJpbmdFeGFyY2giLCJzY2FsZSI6MX1d/cc2f3bce1b/UberBossKeySearingExarch.png"),
            ["uberbosskeyignorance"] = new("UberBossKeyIncarnationOfNeglect", "Lonely Fragment", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9VYmVyQm9zc0tleUluY2FybmF0aW9uT2ZOZWdsZWN0Iiwic2NhbGUiOjF9XQ/ae7eaccae3/UberBossKeyIncarnationOfNeglect.png"),
            ["delvestackablesocketablecurrencyreroll1"] = new("Reroll1x1A", "Primitive Chaotic Resonator", "Resonators", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvUmVyb2xsMXgxQSIsInNjYWxlIjoxfV0/9c7dcd6158/Reroll1x1A.png"),
            ["delvestackablesocketablecurrencyreroll2"] = new("Reroll2x1A", "Potent Chaotic Resonator", "Resonators", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvUmVyb2xsMngxQSIsInNjYWxlIjoxfV0/bee1bcfe36/Reroll2x1A.png"),
            ["delvestackablesocketablecurrencyreroll3"] = new("Reroll2x2A", "Powerful Chaotic Resonator", "Resonators", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvUmVyb2xsMngyQSIsInNjYWxlIjoxfV0/80b90b6b94/Reroll2x2A.png"),
            ["delvestackablesocketablecurrencyreroll4"] = new("Reroll2x2C", "Prime Chaotic Resonator", "Resonators", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvRGVsdmUvUmVyb2xsMngyQyIsInNjYWxlIjoxfV0/c624d45072/Reroll2x2C.png"),
            ["threadabyss"] = new("AbyssThread", "Abyss Thread", "Threads", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvVGhyZWFkcy9BYnlzc1RocmVhZCIsInNjYWxlIjoxfV0/fa2302d9d4/AbyssThread.png"),
            ["threadbestiary"] = new("BestiaryThread", "Bestiary Thread", "Threads", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvVGhyZWFkcy9CZXN0aWFyeVRocmVhZCIsInNjYWxlIjoxfV0/7fd44c21e8/BestiaryThread.png"),
            ["threadbetrayal"] = new("BetrayalThread", "Betrayal Thread", "Threads", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvVGhyZWFkcy9CZXRyYXlhbFRocmVhZCIsInNjYWxlIjoxfV0/fa10b037f1/BetrayalThread.png"),
            ["threadblight"] = new("BlightThread", "Blight Thread", "Threads", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvVGhyZWFkcy9CbGlnaHRUaHJlYWQiLCJzY2FsZSI6MX1d/add7a8099e/BlightThread.png"),
            ["threadbreach"] = new("BreachThread", "Breach Thread", "Threads", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvVGhyZWFkcy9CcmVhY2hUaHJlYWQiLCJzY2FsZSI6MX1d/d600d1d343/BreachThread.png"),
            ["threadexpedition"] = new("ExpeditionThread", "Expedition Thread", "Threads", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvVGhyZWFkcy9FeHBlZGl0aW9uVGhyZWFkIiwic2NhbGUiOjF9XQ/9541c89bf9/ExpeditionThread.png"),
            ["threadincursion"] = new("IncursionThread", "Incursion Thread", "Threads", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvVGhyZWFkcy9JbmN1cnNpb25UaHJlYWQiLCJzY2FsZSI6MX1d/c727d5bfc4/IncursionThread.png"),
            ["threadlegion"] = new("LegionThread", "Legion Thread", "Threads", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvVGhyZWFkcy9MZWdpb25UaHJlYWQiLCJzY2FsZSI6MX1d/819bd1a22b/LegionThread.png"),
            ["threadritual"] = new("RitualThread", "Ritual Thread", "Threads", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvVGhyZWFkcy9SaXR1YWxUaHJlYWQiLCJzY2FsZSI6MX1d/ec35a48af4/RitualThread.png"),
            ["threadultimatum"] = new("UltimatumThread", "Ultimatum Thread", "Threads", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvQ3VycmVuY3kvVGhyZWFkcy9VbHRpbWF0dW1UaHJlYWQiLCJzY2FsZSI6MX1d/74155b9b4e/UltimatumThread.png"),
            ["voidbornvaultkey"] = new("CosmicCoreSupporterVaultKey", "Voidborn Reliquary Key", "Fragments", "/gen/image/WzI4LDE0LHsiZiI6IjJESXRlbXMvTWFwcy9Db3NtaWNDb3JlU3VwcG9ydGVyVmF1bHRLZXkiLCJzY2FsZSI6MX1d/1f2d34a36d/CosmicCoreSupporterVaultKey.png"),
        };

    // CurrencyRemoveMod is Orb of Annulment. Its game art is AnnullOrb.png, not the Orb of
    // Scouring artwork (CurrencyConvertToNormal.png).
    private static readonly IReadOnlyDictionary<string, string> MetadataImageFallbacks =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["removemod"] = "https://web.poecdn.com/image/Art/2DItems/Currency/AnnullOrb.png?scale=1&h=1&w=1",
        };

    private readonly HttpClient _http;
    private readonly AppStore _store;
    private readonly RateLimitTracker _rateLimiter;
    private readonly PoeUserAgent _userAgent;
    private readonly object _gate = new();
    private EconomyCatalogDocument? _document;
    private Dictionary<string, EconomyCatalogItem>? _byAlias;

    public CurrencyCatalog(HttpClient http, AppStore store, RateLimitTracker rateLimiter, PoeUserAgent userAgent)
    {
        _http = http;
        _store = store;
        _rateLimiter = rateLimiter;
        _userAgent = userAgent;
    }

    public IReadOnlyList<EconomyLeague> Leagues => EnsureDocument().Leagues;

    public IReadOnlyList<EconomyCatalogItem> Items => EnsureDocument().Items;

    public async Task<EconomyCatalogDocument> LoadAsync(CancellationToken cancellationToken)
    {
        var cached = _store.LoadEconomyCatalog();
        if (cached is not null)
        {
            SetDocument(MergeSeeds(cached));
        }

        if (!_userAgent.HasValidContactEmail)
        {
            var localOnly = MergeSeeds(cached ?? new EconomyCatalogDocument { UpdatedAt = DateTimeOffset.MinValue });
            SetDocument(localOnly);
            return localOnly;
        }

        // The static item mapping changes infrequently, but `category.current` on the public league
        // list is session-sensitive. Refresh leagues once per app session even when the item catalog
        // is still fresh, so the default softcore league does not linger into a new league launch.
        var cacheFresh = cached is not null && cached.SchemaVersion == CurrentCatalogSchemaVersion &&
                         DateTimeOffset.UtcNow - cached.UpdatedAt < RefreshAge;
        var document = new EconomyCatalogDocument
        {
            SchemaVersion = cached?.SchemaVersion ?? 0,
            UpdatedAt = cached?.UpdatedAt ?? DateTimeOffset.MinValue,
            Items = cached?.Items?.ToList() ?? SeedItems().ToList(),
            Leagues = cached?.Leagues ?? new List<EconomyLeague>(),
        };

        // Download sequentially: a policy header from one response must be observed before the
        // next request is sent. Parallel startup requests would all pass an empty tracker at once.
        byte[]? staticJson = null;
        byte[]? itemJson = null;
        byte[]? leaguesJson = null;
        if (!cacheFresh)
        {
            staticJson = await TryDownloadJsonAsync(StaticUri, cancellationToken).ConfigureAwait(false);
            itemJson = await TryDownloadJsonAsync(ItemsUri, cancellationToken).ConfigureAwait(false);
        }
        leaguesJson = await TryDownloadJsonAsync(LeaguesUri, cancellationToken).ConfigureAwait(false);

        var downloadedItems = new List<EconomyCatalogItem>();
        var staticParsed = false;
        var itemsParsed = false;
        if (staticJson is not null)
        {
            try
            {
                var parsed = ParseItemCatalog(staticJson);
                downloadedItems.AddRange(parsed);
                staticParsed = parsed.Count > 0;
            }
            catch (JsonException)
            {
            }
        }
        if (itemJson is not null)
        {
            try
            {
                var parsed = ParseItemCatalog(itemJson);
                downloadedItems.AddRange(parsed);
                itemsParsed = parsed.Count > 0;
            }
            catch (JsonException)
            {
            }
        }
        if (leaguesJson is not null)
        {
            try
            {
                var leagues = ParseLeagues(leaguesJson);
                if (leagues.Count > 0)
                {
                    document.Leagues = leagues;
                }
            }
            catch (JsonException)
            {
            }
        }
        if (!cacheFresh && staticParsed && itemsParsed)
        {
            document.SchemaVersion = CurrentCatalogSchemaVersion;
            document.UpdatedAt = DateTimeOffset.UtcNow;
        }

        // Fresh endpoint data must win over cached entries so corrected categories, stack sizes,
        // and names are not held hostage by an older catalog. Coalesce the two feeds first so an
        // omitted stack size in one feed does not erase a known value in the other; when the fresh
        // catalog still has no card stack size, keep it unknown instead of reviving a stale default 1.
        var freshItems = MergeItems(downloadedItems, Array.Empty<EconomyCatalogItem>());
        document.Items = freshItems.Count > 0
            ? MergeItems(freshItems, document.Items, replaceUnknownCardStackSize: true)
            : MergeItems(document.Items, Array.Empty<EconomyCatalogItem>());
        document = MergeSeeds(document);
        SetDocument(document);
        try
        {
            _store.SaveEconomyCatalog(document);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A read-only app-data folder should not prevent the cached/fallback catalog from working.
        }

        return document;
    }

    public EconomyCatalogItem Resolve(string metadata)
    {
        var key = NormalizeMetadata(metadata);
        var map = EnsureMap();
        if (ExchangeMetadataAliases.TryGetValue(key, out var knownAlias))
        {
            map.TryGetValue(NormalizeMetadata(knownAlias.CatalogAlias), out var knownItem);
            var catalogImage = knownItem?.Image ?? string.Empty;
            var image = string.IsNullOrWhiteSpace(catalogImage) ? knownAlias.FallbackImage : catalogImage;
            var stackSize = knownItem?.StackSize ?? 1;
            return new EconomyCatalogItem(
                metadata,
                knownItem?.TradeId ?? string.Empty,
                knownAlias.DisplayName,
                image,
                knownAlias.Category,
                stackSize,
                knownItem?.Reward ?? string.Empty,
                knownItem?.RewardTradeId ?? string.Empty,
                knownItem?.RewardCategory ?? string.Empty,
                knownItem?.RewardCount ?? 1);
        }

        if (map.TryGetValue(key, out var direct))
        {
            var image = direct.Image;
            if (string.IsNullOrWhiteSpace(image) && MetadataImageFallbacks.TryGetValue(key, out var fallbackImage))
            {
                image = fallbackImage;
            }

            return direct with
            {
                Metadata = metadata,
                Image = image,
                Category = NormalizeCategory(direct.Category, direct.Name, metadata),
            };
        }

        // Trade catalog image names often omit the type prefix; try the basename suffix too.
        var leaf = key.StartsWith("currency", StringComparison.Ordinal) ? key[8..]
            : key.StartsWith("divinationcard", StringComparison.Ordinal) ? key[13..]
            : key;
        if (map.TryGetValue(leaf, out var byLeaf))
        {
            return byLeaf with { Metadata = metadata, Category = NormalizeCategory(byLeaf.Category, byLeaf.Name, metadata) };
        }

        var fallbackName = HumanizeMetadata(metadata);
        var fallbackCategory = NormalizeCategory(GuessCategory(metadata), fallbackName, metadata);
        return new EconomyCatalogItem(metadata, string.Empty, fallbackName, string.Empty,
            fallbackCategory, fallbackCategory == "Divination Cards" ? 0 : 1);
    }

    public EconomyLeague? CurrentSoftcoreLeague()
    {
        var leagues = Leagues;
        return leagues.FirstOrDefault(league => league.IsCurrent && !IsHardcoreOrSsf(league))
            ?? leagues.FirstOrDefault(league => league.IsCurrent)
            ?? leagues.FirstOrDefault(league => league.Id.Equals("Standard", StringComparison.OrdinalIgnoreCase));
    }

    public IReadOnlyList<EconomyLeague> VisibleLeagues(bool showPrivate)
    {
        var leagues = Leagues.Where(league => showPrivate || !league.IsPrivate)
            .OrderByDescending(league => league.IsCurrent)
            .ThenBy(league => league.Name, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return leagues;
    }

    private async Task<byte[]?> TryDownloadJsonAsync(Uri uri, CancellationToken cancellationToken)
    {
        try
        {
            return await DownloadJsonAsync(uri, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
        {
            return null;
        }
    }

    private async Task<byte[]?> DownloadJsonAsync(Uri uri, CancellationToken cancellationToken)
    {
        if (!_userAgent.HasValidContactEmail)
        {
            return null;
        }

        await _rateLimiter.WaitAsync(cancellationToken).ConfigureAwait(false);
        var userAgentHeader = _userAgent.Header;
        if (userAgentHeader.Length == 0)
        {
            return null;
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.Accept.Add(new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.TryAddWithoutValidation("User-Agent", userAgentHeader);
        using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
            .ConfigureAwait(false);
        _rateLimiter.Observe(response);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        return await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
    }

    private static List<EconomyLeague> ParseLeagues(byte[] json)
    {
        var result = new List<EconomyLeague>();
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var league in root.EnumerateArray())
        {
            var id = ReadString(league, "id");
            if (id.Length == 0)
            {
                continue;
            }

            var name = ReadString(league, "text");
            if (name.Length == 0)
            {
                name = id;
            }

            var category = GetProperty(league, "category");
            var categoryId = ReadString(category, "id");
            var current = ReadBool(category, "current") || ReadBool(league, "current");
            var isPrivate = ReadBool(league, "private") || ReadBool(league, "is_private");
            result.Add(new EconomyLeague(id, name, categoryId, current, isPrivate));
        }

        return result;
    }

    private static List<EconomyCatalogItem> ParseItemCatalog(byte[] json)
    {
        var result = new List<EconomyCatalogItem>();
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        Visit(root, string.Empty, result);
        return result;
    }

    private static void Visit(JsonElement element, string inheritedCategory, List<EconomyCatalogItem> result)
    {
        if (element.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in element.EnumerateArray())
            {
                Visit(child, inheritedCategory, result);
            }
            return;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var hasEntries = GetProperty(element, "entries").ValueKind == JsonValueKind.Array;
        var category = hasEntries
            ? FirstNonEmpty(ReadString(element, "label"), ReadString(element, "id"), inheritedCategory)
            : inheritedCategory;
        var name = FirstNonEmpty(ReadString(element, "text"), ReadString(element, "name"), hasEntries ? string.Empty : ReadString(element, "label"));
        var image = ReadImage(element);
        var id = ReadString(element, "id");
        var metadata = FirstNonEmpty(ReadString(element, "metadata"), ReadString(element, "type"));
        var normalizedCategory = NormalizeCategory(category, name, metadata);
        var stackSize = ReadInt32(element, "stackSize", normalizedCategory == "Divination Cards" ? 0 : 1);
        stackSize = normalizedCategory == "Divination Cards" ? Math.Max(0, stackSize) : Math.Max(1, stackSize);

        if (name.Length > 0 && (image.Length > 0 || metadata.Length > 0))
        {
            var alias = metadata.Length > 0 ? metadata : ImageBasename(image);
            if (alias.Length > 0)
            {
                result.Add(new EconomyCatalogItem(alias, id, name, image, normalizedCategory, stackSize));
            }
        }

        foreach (var property in element.EnumerateObject())
        {
            if (property.Value.ValueKind is JsonValueKind.Array or JsonValueKind.Object)
            {
                Visit(property.Value, category, result);
            }
        }
    }

    private static EconomyCatalogDocument MergeSeeds(EconomyCatalogDocument document)
    {
        var seeds = SeedItems().ToList();
        var seedCardAliases = seeds
            .Where(item => item.Category.Equals("Divination Cards", StringComparison.OrdinalIgnoreCase))
            .Select(item => NormalizeMetadata(item.Metadata))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        // The seed list is the complete Divination Cards catalog; the selected subset lives in
        // settings. Drop older cached card entries that are no longer in that list so removed
        // placeholder cards do not linger after an upgrade.
        var existing = (document.Items ?? new List<EconomyCatalogItem>())
            .Where(item => !item.Category.Equals("Divination Cards", StringComparison.OrdinalIgnoreCase) ||
                           seedCardAliases.Contains(NormalizeMetadata(item.Metadata)))
            .ToList();
        var items = MergeItems(seeds, existing);
        return new EconomyCatalogDocument
        {
            SchemaVersion = document.SchemaVersion,
            UpdatedAt = document.UpdatedAt,
            PatchVersion = document.PatchVersion,
            Leagues = document.Leagues ?? new List<EconomyLeague>(),
            Items = items,
        };
    }

    private static List<EconomyCatalogItem> MergeItems(
        IEnumerable<EconomyCatalogItem> preferred,
        IEnumerable<EconomyCatalogItem> extra,
        bool replaceUnknownCardStackSize = false)
    {
        var result = new Dictionary<string, EconomyCatalogItem>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in extra.Concat(preferred))
        {
            var item = NormalizeCatalogItem(source);
            var alias = NormalizeMetadata(item.Metadata);
            if (alias.Length == 0)
            {
                continue;
            }

            if (!result.TryGetValue(alias, out var existing))
            {
                result[alias] = item;
                continue;
            }

            var category = item.Category.Equals("Other", StringComparison.OrdinalIgnoreCase) &&
                           !existing.Category.Equals("Other", StringComparison.OrdinalIgnoreCase)
                ? existing.Category
                : item.Category;
            var stackSize = category.Equals("Divination Cards", StringComparison.OrdinalIgnoreCase) && replaceUnknownCardStackSize
                ? item.StackSize
                : item.StackSize > 0 ? item.StackSize : existing.StackSize;
            result[alias] = new EconomyCatalogItem(
                item.Metadata,
                item.TradeId.Length > 0 ? item.TradeId : existing.TradeId,
                item.Name.Length > 0 ? item.Name : existing.Name,
                item.Image.Length > 0 ? item.Image : existing.Image,
                category,
                stackSize,
                item.Reward.Length > 0 ? item.Reward : existing.Reward,
                item.RewardTradeId.Length > 0 ? item.RewardTradeId : existing.RewardTradeId,
                item.RewardCategory.Length > 0 ? item.RewardCategory : existing.RewardCategory,
                item.RewardCount > 0 ? item.RewardCount : existing.RewardCount);
        }

        return result.Values.OrderBy(item => item.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static EconomyCatalogItem NormalizeCatalogItem(EconomyCatalogItem item)
    {
        var category = NormalizeCategory(item.Category, item.Name, item.Metadata);
        return item with
        {
            Category = category,
            StackSize = category.Equals("Divination Cards", StringComparison.OrdinalIgnoreCase)
                ? Math.Max(0, item.StackSize)
                : Math.Max(1, item.StackSize),
        };
    }

    private static IEnumerable<EconomyCatalogItem> SeedItems()
    {
        static EconomyCatalogItem Currency(string key, string name, string tradeId, string category = "Currency") =>
            new("Metadata/Items/Currency/" + key, tradeId, name, string.Empty, category);
        static EconomyCatalogItem Card(string key, string name, int stack, string reward, string rewardCategory, int rewardCount = 1) =>
            new("Metadata/Items/DivinationCards/DivinationCard" + key, key.ToLowerInvariant(), name,
                string.Empty, "Divination Cards", stack, reward, string.Empty, rewardCategory, rewardCount);

        var seedItems = new[]
        {
            Currency("CurrencyRerollMagic", "Orb of Alteration", "alt"),
            Currency("CurrencyAddModToMagic", "Orb of Augmentation", "aug"),
            Currency("CurrencyUpgradeMagicToRare", "Regal Orb", "regal"),
            Currency("CurrencyRerollRare", "Chaos Orb", "chaos"),
            Currency("CurrencyUpgradeToRare", "Orb of Alchemy", "alch"),
            Currency("CurrencyConvertToNormal", "Orb of Scouring", "scour"),
            Currency("CurrencyUpgradeToMagic", "Orb of Transmutation", "transmute"),
            Currency("CurrencyAddModToRare", "Exalted Orb", "exalted"),
            Currency("CurrencyModValues", "Divine Orb", "divine"),
            Currency("CurrencyDuplicate", "Mirror of Kalandra", "mirror"),
            Currency("CurrencyCorrupt", "Vaal Orb", "vaal"),
            Currency("CurrencyJewellers", "Jeweller's Orb", "jew"),
            Currency("CurrencyRerollSocketColours", "Chromatic Orb", "chrom"),
            Currency("CurrencyRerollSocketLinks", "Orb of Fusing", "fusing"),
            Currency("CurrencyGemQuality", "Gemcutter's Prism", "gcp", "Quality Currency"),
            Currency("CurrencyFlaskQuality", "Glassblower's Bauble", "bauble", "Quality Currency"),
            Currency("CurrencyInstillingOrb", "Instilling Orb", "instilling"),
            Currency("CurrencyEnkindlingOrb", "Enkindling Orb", "enkindling"),
            new EconomyCatalogItem("Metadata/Items/DivinationCards/DivinationCardDeck", "stacked-deck", "Stacked Deck", "/gen/image/WzI1LDE0LHsiZiI6IjJESXRlbXMvRGl2aW5hdGlvbi9EZWNrIiwic2NhbGUiOjF9XQ/8e83aea79a/Deck.png", "Currency", 20),
            Currency("CurrencyRitualSplinter", "Ritual Splinter", "ritual-splinter", "Splinters"),
            Currency("CurrencyRerollUnique", "Ancient Orb", "ancient"),
            Currency("CurrencyRemoveMod", "Orb of Annulment", "annul"),
            Currency("CurrencyUpgradeToRareAndSetSockets", "Orb of Binding", "binding"),
            Currency("CurrencyRerollMapType", "Orb of Horizons", "horizon"),
            Currency("CurrencyUpgradeMapTier", "Harbinger's Orb", "harbinger"),
            Currency("CurrencyDuplicateShard", "Mirror Shard", "mirror-shard"),
            new EconomyCatalogItem("Delirium", "cluster-fog", "Refracting Fog", string.Empty, "Currency"),
            new EconomyCatalogItem("VillageRune11", "runegraft-of-the-warp", "Runegraft of the Warp", string.Empty, "Runegrafts"),
            Currency("CurrencyAddModToRareShard", "Exalted Shard", "exalted-shard"),
            Currency("CurrencyRerollRareShard", "Chaos Shard", "chaos-shard"),
            Currency("CurrencyFossil", "Fossil", "fossil", "Fossils"),
            Currency("CurrencyResonator", "Resonator", "resonator", "Resonators"),
            new EconomyCatalogItem("Metadata/Items/Currency/CurrencyRerollRareEssence", "essence", "Essence", string.Empty, "Essences"),
            new EconomyCatalogItem("Metadata/Items/Currency/CurrencyRerollRareVeiled", "veiled-exalted-orb", "Veiled Exalted Orb", string.Empty, "Currency"),
            new EconomyCatalogItem("Metadata/Items/Currency/CurrencyDeliriumOrb", "delirium-orb", "Delirium Orb", string.Empty, "Delirium Orbs"),
            Card("TheDoctor", "The Doctor", 8, "Headhunter", "Unique Belt"),
            Card("SuccorOfTheSinless", "Succor of the Sinless", 6, "Bottled Faith", "Unique Flask"),
            Card("FireOfUnknownOrigin", "Fire Of Unknown Origin", 7, "Nimis", "Unique"),
            Card("SevenYearsBadLuck", "Seven Years Bad Luck", 13, "Mirror Shard", "Currency"),
            Card("TheShieldbearer", "The Shieldbearer", 8, "The Squire", "Unique"),
            Card("TheSlumberingBeast", "The Slumbering Beast", 5, "Hinekora's Lock", "Currency"),
            Card("TheLake", "The Lake", 8, "Reflecting Mist", "Currency"),
            Card("TheSoul", "The Soul", 9, "Soul Taker", "Unique"),
            Card("TheProgenyOfLunaris", "The Progeny of Lunaris", 2, "Dying Sun", "Unique"),
            Card("TheNurse", "The Nurse", 8, "The Doctor", "Divination Card"),
            Card("ReflectionOfTheHeart", "Reflection of the Heart", 2, "Kalandra's Touch", "Unique"),
            Card("ISeeBrothers", "I See Brothers", 2, "Fracturing Orb", "Currency", 2),
            Card("TheFormlessSea", "The Formless Sea", 7, "Varunastra", "Unique"),
            Card("DivineBeauty", "Divine Beauty", 12, "Divine Orb", "Currency", 7),
            Card("DarkerHalf", "Darker Half", 3, "Eldritch Chaos Orb", "Currency", 5),
            Card("AlteredPerception", "Altered Perception", 3, "Simulacrum", "Fragments"),
            Card("EnergySword", "Energy Sword", 3, "Ephemeral Edge", "Unique"),
            Card("Checkmate", "Checkmate", 8, "Simulacrum Splinter", "Splinters", 76),
            Card("EternalBonds", "Eternal Bonds", 4, "Replica Cortex", "Unique"),
            Card("Monochrome", "Monochrome", 3, "Valdo's Puzzle Box", "Fragments"),
            Card("TheFortunate", "The Fortunate", 12, "Divine Orb", "Currency", 2),
            Card("TheDeepOnes", "The Deep Ones", 5, "Tidebreaker", "Unique"),
            Card("TheWeddingGift", "The Wedding Gift", 2, "Arakaali's Fang", "Unique"),
            Card("NoTraces", "No Traces", 9, "Orb of Scouring", "Currency", 30),
            Card("LuckyDeck", "Lucky Deck", 9, "Stacked Deck", "Currency", 10),
            Card("HuntersReward", "Hunter's Reward", 3, "The Taming", "Unique"),
            Card("TheHeroicShot", "The Heroic Shot", 1, "Chromatic Orb", "Currency", 17),
            Card("TheUnion", "The Union", 7, "Gemcutter's Prism", "Currency", 10),
            Card("BrothersStash", "Brother's Stash", 1, "Exalted Orb", "Currency", 5),
            Card("TheDragon", "The Dragon", 4, "Coruscating Elixir", "Unique"),
            Card("TheWrath", "The Wrath", 8, "Chaos Orb", "Currency", 10),
            Card("AlluringBounty", "Alluring Bounty", 7, "Exalted Orb", "Currency", 10),
            Card("AbandonedWealth", "Abandoned Wealth", 5, "Exalted Orb", "Currency", 3),
            Card("GuardiansChallenge", "Guardian's Challenge", 4, "Shaper Guardian Map", "Other"),
            Card("SocietysRemorse", "Society's Remorse", 1, "Orb of Alteration", "Currency", 10),
            Card("AvianPursuit", "Avian Pursuit", 3, "Vivid Crystallised Lifeforce", "Currency", 1500),
            Card("UndergroundForest", "Underground Forest", 4, "Grand Eldritch Ichor", "Currency", 10),
            Card("ThePatient", "The Patient", 8, "The Nurse", "Divination Card"),
            Card("AliviasGrace", "Alivia's Grace", 6, "Queen of the Forest", "Unique"),
            Card("TheDemoness", "The Demoness", 5, "Death's Hand", "Unique"),
            Card("TheArmyOfBlood", "The Army of Blood", 6, "Bloodbond", "Unique"),
            Card("TheSurvivalist", "The Survivalist", 3, "Orb of Alchemy", "Currency", 7),
            Card("ChaoticDisposition", "Chaotic Disposition", 1, "Chaos Orb", "Currency", 5),
            Card("CursedWords", "Cursed Words", 13, "Maw of Mischief", "Unique"),
            Card("BrushPaintAndPalette", "Brush, Paint and Palette", 5, "The Artist", "Divination Card"),
            Card("DarkTemptation", "Dark Temptation", 5, "Obliteration", "Unique"),
            Card("TheVisionary", "The Visionary", 6, "Lioneye's Vision", "Unique"),
            Card("TheWolfsShadow", "The Wolf's Shadow", 3, "Hyaon's Fury", "Unique"),
            Card("TheAdventuringSpirit", "The Adventuring Spirit", 6, "Victario's Influence", "Unique"),
            Card("TheSun", "The Sun", 7, "Rise of the Phoenix", "Unique"),
            Card("TheHunger", "The Hunger", 9, "Taste of Hate", "Unique"),
            Card("TheFathomlessDepths", "The Fathomless Depths", 8, "Lightpoacher", "Unique"),
            Card("DesperateCrusade", "Desperate Crusade", 3, "Prism Guardian", "Unique"),
            Card("ThePrinceOfDarkness", "The Prince of Darkness", 6, "Elegant Hubris", "Unique"),
            Card("ThePolymath", "The Polymath", 3, "Astramentis", "Unique"),
            Card("TheSephirot", "The Sephirot", 11, "Divine Orb", "Currency", 10),
            Card("TheSamuraisEye", "The Samurai's Eye", 3, "Watcher's Eye", "Unique"),
            Card("UnrequitedLove", "Unrequited Love", 16, "Mirror Shard", "Currency", 19),
            Card("TheApothecary", "The Apothecary", 5, "Mageblood", "Unique Belt"),
            Card("MawrBlaidd", "Mawr Blaidd", 16, "Eyes of the Greatwolf", "Unique"),
            Card("History", "History", 5, "Hinekora's Lock", "Currency", 2),
            Card("TheImmortal", "The Immortal", 10, "House of Mirrors", "Divination Card"),
            Card("HouseOfMirrors", "House of Mirrors", 9, "Mirror of Kalandra", "Currency"),
        };
        return seedItems.Concat(DivinationCards.All.Select(card => new EconomyCatalogItem(
            DivinationCards.MetadataFor(card.Key),
            card.Key.ToLowerInvariant(),
            card.Name,
            string.Empty,
            "Divination Cards",
            card.StackSize,
            card.Reward,
            string.Empty,
            card.RewardCategory,
            card.RewardCount)));
    }

    private EconomyCatalogDocument EnsureDocument()
    {
        lock (_gate)
        {
            return _document ??= MergeSeeds(_store.LoadEconomyCatalog() ?? new EconomyCatalogDocument());
        }
    }

    private Dictionary<string, EconomyCatalogItem> EnsureMap()
    {
        lock (_gate)
        {
            if (_byAlias is not null)
            {
                return _byAlias;
            }

            var map = new Dictionary<string, EconomyCatalogItem>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in EnsureDocument().Items)
            {
                AddAlias(map, NormalizeMetadata(item.Metadata), item);
                AddAlias(map, NormalizeMetadata(item.TradeId), item);
                AddAlias(map, NormalizeMetadata(ImageBasename(item.Image)), item);
                AddAlias(map, NormalizeMetadata(item.Name), item);
            }

            _byAlias = map;
            return map;
        }
    }

    private void SetDocument(EconomyCatalogDocument document)
    {
        lock (_gate)
        {
            _document = document;
            _byAlias = null;
        }
    }

    private static void AddAlias(Dictionary<string, EconomyCatalogItem> map, string key, EconomyCatalogItem item)
    {
        if (key.Length > 0 && !map.ContainsKey(key))
        {
            map[key] = item;
        }
    }

    private static bool IsHardcoreOrSsf(EconomyLeague league) =>
        league.Id.Contains("hardcore", StringComparison.OrdinalIgnoreCase) ||
        league.Id.Contains("ssf", StringComparison.OrdinalIgnoreCase) ||
        league.Id.Contains("ruthless", StringComparison.OrdinalIgnoreCase) ||
        league.Category.Contains("hardcore", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeCategory(string category, string name = "", string metadata = "")
    {
        // Preserve specific item identity over a broad trade-catalog category. Faustus snapshots
        // can label fragments as Threads; only actual thread names/metadata belong in that group.
        // The three separate Memory Thread items are intentionally excluded from Threads.
        var isMemoryThread = metadata.Contains("MemoryThread", StringComparison.OrdinalIgnoreCase) ||
                             name.Contains("Memory Thread", StringComparison.OrdinalIgnoreCase);
        var isThreadItem = !isMemoryThread &&
                           (name.EndsWith("Thread", StringComparison.OrdinalIgnoreCase) ||
                            metadata.Contains("/Items/Threads/", StringComparison.OrdinalIgnoreCase));
        if (isThreadItem) return "Threads";
        if (category.Contains("thread", StringComparison.OrdinalIgnoreCase)) return "Fragments";

        // Astrolabes have appeared in both the Currency and Fragments trade catalogs. Exclude
        // equipment with Astrolabe in its base-item name by limiting the name-based rule to these
        // stackable categories.
        var isCurrencyOrFragment = category.Equals("Currency", StringComparison.OrdinalIgnoreCase) ||
                                   category.Equals("Fragments", StringComparison.OrdinalIgnoreCase);
        if (category.Contains("astrolabe", StringComparison.OrdinalIgnoreCase) ||
            (isCurrencyOrFragment &&
             (name.Contains("astrolabe", StringComparison.OrdinalIgnoreCase) ||
              metadata.Contains("astrolabe", StringComparison.OrdinalIgnoreCase))))
            return "Astrolabes";
        if (category.Contains("catalyst", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("catalyst", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("catalyst", StringComparison.OrdinalIgnoreCase))
            return "Catalysts";
        if (category.Contains("chisel", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("chisel", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("chisel", StringComparison.OrdinalIgnoreCase))
            return "Chisels";

        if (category.Contains("runegraft", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("runegraft", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("runegraft", StringComparison.OrdinalIgnoreCase))
            return "Runegrafts";
        if (category.Contains("allflame", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("allflame", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("allflame", StringComparison.OrdinalIgnoreCase))
            return "Allflame Embers";
        if (category.Contains("tattoo", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("tattoo", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("tattoo", StringComparison.OrdinalIgnoreCase))
            return "Tattoos";
        if (category.Contains("ducat", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("ducat", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("ducat", StringComparison.OrdinalIgnoreCase))
            return "Ducats";
        if (category.Contains("enshrouding", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("enshrouding", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("enshrouding", StringComparison.OrdinalIgnoreCase))
            return "Enshrouding Crystals";
        if (category.Contains("artifact", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("artifact", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("artifact", StringComparison.OrdinalIgnoreCase))
            return "Artifacts";

        // Some resonator metadata is nested below DelveCrafting. Classify the more specific
        // socketable-currency path before the generic DelveCrafting fossil rule.
        if (category.Contains("resonator", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("resonator", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("resonator", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("DelveSocketableCurrency", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("SocketableCurrency", StringComparison.OrdinalIgnoreCase))
            return "Resonators";
        // Stacked Deck lives in the Divination Cards metadata folder but is a stackable currency item.
        if (name.Equals("Stacked Deck", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("DivinationCardDeck", StringComparison.OrdinalIgnoreCase) ||
            category.Equals("Stacked Deck", StringComparison.OrdinalIgnoreCase))
            return "Currency";
        if (category.Contains("divination", StringComparison.OrdinalIgnoreCase) ||
            category.Contains("card", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("DivinationCard", StringComparison.OrdinalIgnoreCase))
            return "Divination Cards";
        // Timeless Emblems have their own market category instead of appearing under Fragments.
        if (category.Contains("timeless emblem", StringComparison.OrdinalIgnoreCase) ||
            (name.Contains("timeless", StringComparison.OrdinalIgnoreCase) &&
             name.Contains("emblem", StringComparison.OrdinalIgnoreCase)) ||
            (metadata.Contains("timeless", StringComparison.OrdinalIgnoreCase) &&
             metadata.Contains("emblem", StringComparison.OrdinalIgnoreCase)))
            return "Timeless Emblems";

        // Delirium Orbs and Chisels remain grouped by their actual item type; all other Scarabs
        // stay under Currency so the UI does not expose a separate Scarabs category.
        if (category.Contains("delirium orb", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("delirium orb", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("DeliriumOrb", StringComparison.OrdinalIgnoreCase))
            return "Delirium Orbs";
        if (category.Contains("scarab", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("scarab", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("scarab", StringComparison.OrdinalIgnoreCase))
            return "Currency";
        // Splinters are fragments, but they are many rows that players scan together.
        if (name.Contains("splinter", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("splinter", StringComparison.OrdinalIgnoreCase))
            return "Splinters";
        if (category.Contains("fragment", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("fragment", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("fragment", StringComparison.OrdinalIgnoreCase))
            return "Fragments";
        if (category.Contains("fossil", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("fossil", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("fossil", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("DelveCrafting", StringComparison.OrdinalIgnoreCase))
            return "Fossils";
        if (category.Contains("essence", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("essence", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("essence", StringComparison.OrdinalIgnoreCase))
            return "Essences";
        if (category.Contains("lifeforce", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("lifeforce", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("lifeforce", StringComparison.OrdinalIgnoreCase))
            return "Lifeforce";
        if (category.Contains("omen", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("omen", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("omen", StringComparison.OrdinalIgnoreCase))
            return "Omens";
        if (category.Contains("oil", StringComparison.OrdinalIgnoreCase) || HasWord(name, "oil") ||
            HasWord(name, "oils") || metadata.Contains("oil", StringComparison.OrdinalIgnoreCase))
            return "Oils";
        if (category.Contains("tainted currency", StringComparison.OrdinalIgnoreCase) ||
            (category.Equals("Currency", StringComparison.OrdinalIgnoreCase) &&
             (name.Contains("tainted", StringComparison.OrdinalIgnoreCase) ||
              metadata.Contains("Tainted", StringComparison.OrdinalIgnoreCase) ||
              (metadata.Contains("Hellscape", StringComparison.OrdinalIgnoreCase) &&
               !metadata.Contains("HellscapeModValues", StringComparison.OrdinalIgnoreCase)))))
            return "Tainted Currency";
        if (category.Contains("eldritch currency", StringComparison.OrdinalIgnoreCase) ||
            (category.Equals("Currency", StringComparison.OrdinalIgnoreCase) &&
             (name.Contains("eldritch", StringComparison.OrdinalIgnoreCase) ||
              metadata.Contains("eldritch", StringComparison.OrdinalIgnoreCase))))
            return "Eldritch Currency";
        // Quality currency is a split of Currency; Tainted quality items returned above.
        if (name.Contains("whetstone", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("armourer's scrap", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("gemcutter's prism", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("glassblower's bauble", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("ArmourQuality", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("ArmourersScrap", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("Whetstone", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("GemQuality", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("CurrencySimple", StringComparison.OrdinalIgnoreCase))
            return "Quality Currency";
        if (category.Contains("currency", StringComparison.OrdinalIgnoreCase)) return "Currency";
        return category.Length == 0 ? "Other" : category;
    }

    private static string GuessCategory(string metadata)
    {
        if (metadata.Contains("DivinationCard", StringComparison.OrdinalIgnoreCase)) return "Divination Cards";
        if (metadata.Contains("Resonator", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("DelveSocketableCurrency", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("SocketableCurrency", StringComparison.OrdinalIgnoreCase)) return "Resonators";
        if (metadata.Contains("Fossil", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("DelveCrafting", StringComparison.OrdinalIgnoreCase)) return "Fossils";
        if (metadata.Contains("Essence", StringComparison.OrdinalIgnoreCase)) return "Essences";
        if (metadata.Contains("Scarab", StringComparison.OrdinalIgnoreCase)) return "Currency";
        if (metadata.Contains("Oil", StringComparison.OrdinalIgnoreCase)) return "Oils";
        if (metadata.Contains("Omen", StringComparison.OrdinalIgnoreCase)) return "Omens";
        if (metadata.Contains("Splinter", StringComparison.OrdinalIgnoreCase)) return "Splinters";
        if (metadata.Contains("Fragment", StringComparison.OrdinalIgnoreCase)) return "Fragments";
        if (metadata.Contains("GemQuality", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("Whetstone", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("ArmourersScrap", StringComparison.OrdinalIgnoreCase) ||
            metadata.Contains("CurrencySimple", StringComparison.OrdinalIgnoreCase)) return "Quality Currency";
        if (metadata.Contains("Currency", StringComparison.OrdinalIgnoreCase)) return "Currency";
        return "Other";
    }

    private static bool HasWord(string text, string word)
    {
        var start = 0;
        while ((start = text.IndexOf(word, start, StringComparison.OrdinalIgnoreCase)) >= 0)
        {
            var end = start + word.Length;
            var leftBoundary = start == 0 || !char.IsLetterOrDigit(text[start - 1]);
            var rightBoundary = end == text.Length || !char.IsLetterOrDigit(text[end]);
            if (leftBoundary && rightBoundary)
            {
                return true;
            }
            start = end;
        }
        return false;
    }

    private static string HumanizeMetadata(string metadata)
    {
        var leaf = metadata.Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? metadata;
        foreach (var prefix in new[] { "DivinationCard", "Currency", "Metadata" })
        {
            if (leaf.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                leaf = leaf[prefix.Length..];
            }
        }

        if (leaf.Length == 0)
        {
            return "Unknown exchange item";
        }

        var chars = new List<char>(leaf.Length + 8);
        for (var i = 0; i < leaf.Length; i++)
        {
            var current = leaf[i];
            if (i > 0 && char.IsUpper(current) && (char.IsLower(leaf[i - 1]) || (i + 1 < leaf.Length && char.IsLower(leaf[i + 1]))))
            {
                chars.Add(' ');
            }
            chars.Add(current);
        }

        return new string(chars.ToArray()).Replace('_', ' ').Trim();
    }

    private static string NormalizeMetadata(string value)
    {
        var leaf = value.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? value;
        leaf = leaf.ToLowerInvariant();
        if (leaf.StartsWith("divinationcard", StringComparison.Ordinal)) leaf = leaf[13..];
        // Essence catalog IDs commonly use the short art key (for example Rage5), while the
        // exchange metadata wraps it as CurrencyEssenceRage5. Canonicalize that family prefix so
        // all essence tiers resolve to their catalog entries without deriving names from labels.
        const string currencyEssencePrefix = "currencyessence";
        if (leaf.StartsWith(currencyEssencePrefix, StringComparison.Ordinal) && leaf.Length > currencyEssencePrefix.Length)
        {
            leaf = leaf[currencyEssencePrefix.Length..];
        }
        else if (leaf.StartsWith("currency", StringComparison.Ordinal))
        {
            leaf = leaf[8..];
        }
        return new string(leaf.Where(char.IsLetterOrDigit).ToArray());
    }

    private static string ImageBasename(string image)
    {
        if (string.IsNullOrWhiteSpace(image)) return string.Empty;
        var path = image.Split('?', '#')[0].Replace('\\', '/');
        return Path.GetFileNameWithoutExtension(path);
    }

    private static string FirstNonEmpty(params string[] values) => values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? string.Empty;

    private static string ReadImage(JsonElement element)
    {
        foreach (var key in new[] { "image", "icon", "imageUrl", "image_url", "iconUrl", "icon_url" })
        {
            var image = ReadImageValue(GetProperty(element, key), 0);
            if (image.Length > 0)
            {
                return image;
            }
        }

        return string.Empty;
    }

    private static string ReadImageValue(JsonElement value, int depth)
    {
        if (depth > 4)
        {
            return string.Empty;
        }
        if (value.ValueKind == JsonValueKind.String)
        {
            return value.GetString() ?? string.Empty;
        }
        if (value.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in value.EnumerateArray())
            {
                var image = ReadImageValue(child, depth + 1);
                if (image.Length > 0)
                {
                    return image;
                }
            }
            return string.Empty;
        }
        if (value.ValueKind == JsonValueKind.Object)
        {
            foreach (var key in new[] { "url", "src", "path", "href", "image", "icon", "cdn" })
            {
                var image = ReadImageValue(GetProperty(value, key), depth + 1);
                if (image.Length > 0)
                {
                    return image;
                }
            }
        }

        return string.Empty;
    }

    private static string ReadString(JsonElement element, string name)
    {
        var value = GetProperty(element, name);
        return value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
    }

    private static int ReadInt32(JsonElement element, string name, int fallback)
    {
        var value = GetProperty(element, name);
        return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var parsed) ? parsed
            : value.ValueKind == JsonValueKind.String && int.TryParse(value.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) ? parsed
            : fallback;
    }

    private static bool ReadBool(JsonElement element, string name)
    {
        var value = GetProperty(element, name);
        return value.ValueKind is JsonValueKind.True ||
               (value.ValueKind == JsonValueKind.String && bool.TryParse(value.GetString(), out var result) && result);
    }

    private static JsonElement GetProperty(JsonElement element, string name)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase)) return property.Value;
            }
        }
        return default;
    }
}
