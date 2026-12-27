# Playtest Notes (Anti-Slop Evidence)

Required by the Anti-Slop Content Gate (`AGENTS.md`) and audits `V6`/`V7`. Keep entries short and honest; one per content batch/system.

## Template
- **Task/PR:**
- **What the player should feel or remember:**
- **Player decision it changes (or lantern/dread link):**
- **Evidence (manual run / test name / telemetry):**
- **Verdict (keep / rework / cut):**

## Entries
<!-- Add newest entries at the top. -->

### T23.1 — Zone Faction Ecology Shifts (One Authored Shift per Zone)
- **Task/PR:** T23.1
- **What the player should feel or remember:** Each dark zone has one authored second face. CursedWoods' bandits are overrun into wolf country after Human kills; AshSwamp's surviving cultists take the causeway after a bad ambush; SunkenCatacombs floods with slow drowned dead once the Crypt Warden falls; CharredAbbey's own pyre gives back ash-wrapped horrors after Monster kills; BlackmireBastion's mortal scavengers strip the empty bastion once the Void Shepherd falls; some pilgrimages wake the Ash Ring's fallen memory. The journal map names the change in two sentences, and corpse clues with bestiary tags mark the aftermath.
- **Player decision it changes (or lantern/dread link):** Shifts recolor enemy composition and place readable corpse traces, so the lantern budget changes with the zone's new dominant faction: wolf-heavy CursedWoods punishes dark travel, monster-heavy CharredAbbey hides ash horrors until the lantern lifts, and human scavengers in BlackmireBastion spot a lit lantern first. The Ash Ring's omen deliberately warns that Dread climbs in the unlit arena before the first wave. The decision is whether to trust the old route's lantern rhythm or re-scout a known zone whose faction balance has flipped.
- **Evidence (manual run / test name / telemetry):** `ShippedZonesDefineSixAuthoredEcologyShiftsWithValidTracesAndOmenKeys`, `UnknownEcologyFactionEntriesAreIgnoredWithWarnings`, `EcologyShiftDeltaAppliesAndSpawnsTracePropsThroughWorldPropSpawner`, `EcologyTransitionRulesUseKillsBossFlagsAndDeterministicRunSeed`, `EcologyStateSurvivesSaveRoundTripAndResetsForNewRun`, `MapOmenAppearsOnlyWhileTheZoneEcologyShiftIsActive`.
- **Verdict (keep / rework / cut):** Keep — needs a manual run through two zones to confirm the corpse traces read as authored aftermath and the omen text fits the journal map panel without crowding the legend.

### T22.4 — Bestiary & Journal Completion Rewards (Per-Zone Boons + Epilogue)
- **Task/PR:** T22.4
- **What the player should feel or remember:** Mastering a zone's bestiary stops being a completion checkbox and changes how that zone is played: dry-lantern patience in CursedWoods, harder hits on AshSwamp monsters, longer oil in the Sunken Catacombs, faster lit-lantern calm in Charred Abbey, and slower Dread in Blackmire Bastion. Finishing the whole ledger closes the Journal with an authored epilogue that names the change: the dark is no longer terror, only a grammar you have learned.
- **Player decision it changes (or lantern/dread link):** Four of five boons sit on the lantern/dread axis and reward different local choices: *Hollowwood Vigil* makes a dry lantern viable in the woods, *Crypt-Wick Reserve* buys extra corridor time in the catacombs, *Brazier Calm* speeds Dread decay in the abbey but still enrages the Inquisitor, and *Void-Warded Mind* softens the final zone's Dread climb. *Mire-Tempered Edge* deliberately steps off the axis to reward stand-and-fight against AshSwamp's monster family. The old per-archetype tier-3 bonus layer is retired; the one-time migration flag prevents double rewards on old saves.
- **Evidence (manual run / test name / telemetry):** `ZoneBestiaryCompletionAwardsBoonExactlyOnceAndSetsZoneMultiplier`, `ZoneProgressCountsOnlyFullyMasteredArchetypes`, `ZoneBoonsAndEpiloguePersistThroughSaveData`, `LegacySaveMigrationFlagSkipsRetroactiveBoonsAndStaysMigrated`, `GlobalBestiaryCompletionUnlocksAuthoredEpilogueInJournalLoreTab`, `ZoneBoonsStayWithinSanityBoundsAndCoverEveryBestiaryEntry`, `ZoneBoonAndEpilogueLocalizationResolveWithTwoSentencesInBothLocales`, `CursedWoodsBoonHalvesDryLanternDreadRiseThroughStealthSystem`.
- **Verdict (keep / rework / cut):** Keep — needs a manual run to confirm the BestiaryOverlay boon scroll reads cleanly and that AshSwamp's 15% monster bonus feels distinct without becoming mandatory.

### T22.3 — Skill Branch Choice (One Either/Or Tier-5 Capstone per Class)
- **Task/PR:** T22.3
- **What the player should feel or remember:** Reaching the tier-5 milestone is a commitment, not another point spend. Each class gets two mutually exclusive capstones offered in one branch prompt: Vanguard chooses *Bulwark* (stand ground, more health and stamina regen, slower step) or *Riposte* (stronger, faster strikes with a thinner health pool); Stalker chooses *Long Shadow* (faster feet and deeper stamina, frailer body) or *Bleeding Strikes* (brutal committed damage, slower step); WitchHunter chooses *Snap-Shot Combo* (dexterity and stamina regen, shallow health) or *Hunter's Kit* (deep stamina and sturdier health, weaker melee arm). The unchosen option stays locked for the run, so the choice reads as an identity.
- **Player decision it changes (or lantern/dread link):** Each pair sets a distinct combat posture through tradeoffs in existing stats, so the player commits to a movement/durability or damage rhythm instead of accumulating generic bonuses. The capstones deliberately do not touch the lantern↔dread axis: lantern oil, stealth and Dread keep their own economy, so the tier-5 choice deepens class role without adding a second reward layer to the same axis.
- **Evidence (manual run / test name / telemetry):** `ShippedCapstonesFormOneTierFivePairPerClass`, `CapstoneIsRefusedBelowTierFiveAndOfferedAtTheMilestone`, `EveryCapstoneBranchIsFunctionalAndLocksItsSiblingForEveryClass`, `CapstoneChoicePersistsThroughSaveAndLoadAndUnchosenStaysLocked`, `CapstonePromptReusesTheChoiceDialogueAndConfirmsTheSelectedSkill`, `CapstoneProseIsLocalizedInEnglishAndPolishWithAuthoredSentences`, `CapstoneOfferLeavesLevelingPlacementMathUnchanged`.
- **Verdict (keep / rework / cut):** Keep — needs a manual run with one class at level 5 to check that the branch prompt shows both options clearly mid-combat and that the slower-step capstones do not feel like a straight downgrade.

### T22.2 — Relic Archetype Expansion (4 Authored Relics, Total 8)
- **Task/PR:** T22.2
- **What the player should feel or remember:** Each cursed relic should now ask a different question at the campfire. *Warden's Caged Ember* hits harder only while the lantern burns and leaves the hands weak when the oil runs dry; *Mirebound Whisper-Stone* turns rising Dread into real damage at the cost of faster Dread and heavier hits; *Duelist's Broken Oath* makes parries refund stamina and shatter guard, but backstep costs more; *Hollow Tithe Chalice* makes catalysts hit and burn harder while the sword arm weakens.
- **Player decision it changes (or lantern/dread link):** Three of the four sit directly on the lantern↔dread axis. The Ember makes oil economy a damage decision, the Whisper-Stone makes staying unlit and afraid a deliberate build choice (and makes resting at camp cut your output), and the Chalice lets a catalyst player trade melee strength for ritual power. The Oath deliberately ignores lantern/dread and instead forces standing ground against guard-heavy enemies.
- **Evidence (manual run / test name / telemetry):** `ShippedRelicCatalogShipsEightRelicsWithUniqueIdsNamesAndEffects`, `NewRelicsAreReferencedByRareValidDropTableEntries`, `RelicLocalizationKeysMatchBetweenEnglishAndPolish`, `NewRelicFlavorResolvesWithAtLeastTwoSentencesInBothLocales`, `NewRelicEffectsStayWithinSanityBoundsAndCarryTheirArchetypeTwist`, `NewRelicLanternAndDreadMultipliersFollowTheRules`, `NewRelicsRollDeterministicallyFromSeededLootTables`, `CatalystRelicEmpowersCatalystDamage`.
- **Verdict (keep / rework / cut):** Keep — needs a manual run with the Ember and Whisper-Stone to check the damage swing is readable in the HUD and that the rare drop chance (1.5%–2%) feels earned rather than grindy.

### T22.1 — Run Vows (4 Handcrafted Risk/Reward Modifiers) & Ascension Tiers
- **Task/PR:** T22.1
- **What the player should feel or remember:** The run starts with a spoken promise, not a slider. *Unlit Pilgrim* trades sight for coin and relic luck; *Dreadbound* keeps the whisper close for relic drops; *Bloodprice* buys faster growth with harder blows; *Ashen Oath* turns every campfire rest into a toll paid by a doubled boss purse.
- **Player decision it changes (or lantern/dread link):** Each vow pushes a real playstyle choice on the lantern↔dread axis. Unlit Pilgrim makes a dry lantern the opening move and forces oil budgeting against stealth; Dreadbound sets a Dread floor of 50 so resting never fully calms the meter; Bloodprice raises the cost of every trade blow; Ashen Oath makes campfire rests a gold decision and rewards boss hunting.
- **Evidence (manual run / test name / telemetry):** `VowsTests` (modifier math, save/load roundtrip, NG+ tier mapping, en/pl parity, flavor sentence counts, zero-allocation query), `ShippedVowsCarryExactAuthoredNumbers`, `NewGamePlusTierEnablesVowsAtOrBelowTheCycle`.
- **Verdict (keep / rework / cut):** Keep — needs a manual run at NG+ cycle 2 and a fresh run with Unlit Pilgrim to check that the dry lantern opening and the 25-gold rest toll read clearly in the HUD.

### T21.3 — Camp Trial of Ash (Boss Rush Arena)
- **Task/PR:** T21.3
- **What the player should feel or remember:** The Ashen Brazier beside the camp asks a plain question: is the build ready? It replays only bosses already broken in this pilgrimage, in the order the campaign broke them, with no coin and no XP on the line. Victory drops the player back beside the brazier, so a bad parry costs time, not progress.
- **Player decision it changes (or lantern/dread link):** Players test a catalyst off-hand, a guard rhythm or a lantern-oil budget against a real boss instead of a dummy. The arena is dark and has no campfire, so the lantern↔dread trade-off still applies, but the zero-penalty death rule makes an unlit, high-dread attempt a safe experiment.
- **Evidence (manual run / test name / telemetry):** `NoDefeatedBossKeepsTheBrazierClosed`, `WavesSpawnInAuthoredOrderAndOnlyWithDefeatedBosses`, `TrialBossPaysNoExperienceOrGold`, `VictoryReturnsThePlayerToCampAndClearsTheWave`, `DeathInTheTrialKeepsExperienceAndReturnsToCamp`, `LeavingTheArenaEndsTheRunAndRestoresTheDeathPenalty`, `TrialBrazierOpensItsAuthoredConversationWhenNoBossIsDefeated`.
- **Verdict (keep / rework / cut):** Keep — needs a manual run with a mid-game build to check that the Crypt Warden -> Void Shepherd ramp feels like practice, not a chore loop.

### T21.2 — Dread-Reactive Heartbeat & Whisper Layer
- **Task/PR:** T21.2
- **What the player should feel or remember:** Above 50 Dread a low double-thump heartbeat and faint breathy whisper swell into the mix, growing toward a dull roar at 100 Dread; lighting the lantern or resting at a campfire cuts it dead, so safety has an audible exhale.
- **Player decision it changes (or lantern/dread link):** Direct lantern↔dread link: the pulse only exists while the player stays unlit and Dread is high, pushing the player to spend oil or rest. Capped at 0.65 volume and kept 6 dB under one-shots so combat hit, parry and telegraph cues stay readable.
- **Evidence (manual run / test name / telemetry):** `DreadPulseVolumeCurveRisesFrom50To65At100`, `DreadPulseStartsAbove50AndScalesToTheCurveAndSettings`, `LightingTheLanternCutsTheDreadPulseAtOnce`, `RestingAtCampfireCutsAndSuppressesTheDreadPulse`, `DreadPulseTickAllocatesNothing`, `ManifestShipsTheDreadPulseLoop`.
- **Verdict (keep / rework / cut):** Keep — needs a manual mix pass in CursedWoods combat to confirm the whisper layer does not mask enemy windup cues over long fights.

### T21.1 — Zero-Allocation Biome Weather Particles
- **Task/PR:** T21.1
- **What the player should feel or remember:** Each dark zone has its own air — grey ash drifting in AshSwamp, slanted rain in CursedWoods, rising orange embers in CharredAbbey, pale drifting spores in SunkenCatacombs — so stepping through a portal reads as a change of place before any enemy appears.
- **Player decision it changes (or lantern/dread link):** Weather is low-alpha (1x1 / 1x3 px, no screen-covering sheets) so trap and telegraph readability stays intact; in the darker zones the particles only catch light near the lantern, reinforcing the lantern↔dread axis by making the unlit dark feel emptier.
- **Evidence (manual run / test name / telemetry):** `WeatherKindMapsFromZoneId`, `WeatherUpdateIsDeterministicAndStaysInsideTheViewBox`, `WeatherUpdateAndRectCollectionDoNotAllocate` (0 bytes allocated over 60 frames x 4 biomes).
- **Verdict (keep / rework / cut):** Keep — needs a manual readability pass on AshSwamp (dense ash) and CursedWoods rain to confirm telegraphs/traps are not obscured at 1080p.
