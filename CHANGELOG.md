## 0.4.42 — MeitouClient 0.57.0 only (Windows x64)

- Adapted prisoner and casualty transfers to the client’s shoulder link. An outdated link could stop saddle commands and leave riders suspended after loading a prisoner.
- Mounted crossbowmen now check the firing lane at the client’s new combat check. The exception for an unreachable walking route is limited to automatic attacks from the deck.
- When retargeting, deck archers use the client’s priorities and targeting restrictions. They still need a clear shot. The current target no longer takes unconditional priority. Manual Attack All uses the standard target finder.
- A rider waiting for safe ground after losing the saddle remains identifiable to the client’s emergency release system. The client also tracks the persistent IDs of casualties in unloaded wild squads.
- After the beast dies or loses its saddle, riders and prisoners look for safe footing near the beast’s last supported step, not its falling body. They wait if that surface is unavailable. Without a known nearby foothold, automatic dismounting can remain blocked rather than sending someone to a different floor. A knockout alone does not release prisoners.

## 0.4.39 — Prisoner transfers, injured riders and pack stacking

- Fixed a timing issue: loading a prisoner while the handler was still lifting them could put them straight back on the handler’s shoulder.
- Carry an unconscious squadmate to a free seat and choose Saddle → Deck → Load injured. They lie on deck without taking up a cage.
- Barefoot riders no longer take damage from acidic ground below the deck. When an NPC wants to talk, the notice names the rider and their seat.
- After restock, look for both packs at Nomad settlement shops as well as United Cities farms. Both packs now use the Garru stacking multiplier (×6) for stackable items.
- The game prioritizes loading the saddled beast’s model.

## 0.4.38 — Saddle lights on MeitouClient 0.42.0

- Attach all six lantern lights once, whether the client selects an animal race or uses the previous appearance builder. No changes to art, equipment, balance or save data.

## 0.4.37 — Mounted crossbow fix for MeitouClient 0.35.0

- Fixed an error that could occur when a rider checked whether a shot was clear. The mod now uses the same terrain and obstacle check as the client, including on earlier versions.
- No changes to saddle requirements, equipment, models or save data.

## 0.4.36 — Startup fix for MeitouClient 0.33.0

- Updated the saddle drop check for the new inventory method. Earlier clients still use their original checks.
- The Transport Saddle still requires age 100. No changes to gear, models, mod ID or save data.

## 0.4.35 — Trade compatibility with MeitouClient 0.28.1

- Fixed the startup failure on 0.28.1. The mod now checks the seller in the current trade window, while keeping the earlier trade interface for older clients.
- Nomads still sell unequipped beasts. Buy the Transport Saddle and Nomad Panniers separately from United Cities farm shops. The saddle still requires age 100 or higher.
- No changes to game records, models, textures, icons, balance or save format. The caravan and all seven riders were checked after a save and restart on 0.28.1. No new game or manual manifest edits are needed.

## 0.4.34 — Saddle compatibility with MeitouClient 0.27

- Fixed a startup error on MeitouClient 0.27 when the mod connected to the inventory drag-and-drop check. The transport saddle still requires **Age 100**. No manual manifest edits are needed.
- Tested the same build on **0.26.2** and **0.27.1-nightly.20261211.2**: the caravan started with seven riders, the saddle age check worked, and a medic treated the beast. On the nightly we also saved and reloaded the crew and a captive in separate games.
- No changes to gameplay, balance, models or textures. The minimum remains **0.26.2**. Other client builds are not guaranteed. This update does not address the report about the beast not attacking.

## 0.4.33 — MeitouClient compatibility

- Fixed a version check that prevented the mod’s code from loading on MeitouClient 0.26.3 nightly. The minimum is now **0.26.2**, with no upper version limit. There is no need to edit the mod manifest.
- Tested on **0.26.2** and **0.26.3-nightly.20261206**: the mod settings appeared, a Cage Beast equipped Nomad Panniers, and a medic bandaged the animal. Later client builds are not automatically guaranteed compatible.
- No gameplay, balance, equipment or model changes in this update. The report about the beast not attacking has not been verified as fixed.

## What’s new in 0.4.32 (since 0.4.29)

- **New cargo panniers for all ages.** Even a pup can wear Cage Beast Nomad Panniers and eat suitable food straight from the pack. They cost 700 cats at the same United Cities farm shops that sell the transport saddle. The two packs share a slot; the saddle still requires an age score of 100.
- **Vanilla balance restored.** Base health per part is down from 600 to 200, and blood capacity is back to the race’s vanilla values. The extra 33 Toughness and the fixed 1.30× elder skill multiplier are gone. Age and training still matter. Hunger stays at 2.1×.
- **Six in-game settings.** Under Settings → Mods, adjust skills, Toughness (50–300% each) and health (50–500%) separately. Boosted levels are capped at 100 and health at 1,000 HP per part. Toggle the three mod convoys and wild herds on or off and adjust their weight in new encounter rolls (25–300%). The sixth setting controls the capacity of both packs.
- **Both packs default to 400 cells**, the size of a Garru backpack. The saddle’s former 720-cell grid is still available as the maximum setting. Items outside a smaller grid are kept: move them inside the new bounds, save and reload.
- **Automatic first aid from the deck.** A rider with a first aid kit and a permanent Medic job can bandage the carrier at rest or on the move. No need to dismount or choose Treat carrier for every wound. The manual command is still available.
