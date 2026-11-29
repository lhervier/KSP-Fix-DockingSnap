# Docking Snap Fix

> [!IMPORTANT]
> **This mod is no longer maintained here.** It has been merged into **[No More Workarounds](https://github.com/lhervier/KSP-Fix-NoMoreWorkarounds)**,
> a single pack of fixes for KSP 1.12: this fix now lives in [its documentation](https://github.com/lhervier/KSP-Fix-NoMoreWorkarounds/tree/main/docs/docking/docking-snap).
>
> If you installed it, remove its `GameData/KSPFixDockingSnap` folder before installing No More Workarounds,
> or its patches would be applied twice.

**⚠️ Not finished yet.** This is a new fix, not a finished mod. The code and the conclusions on this page can still
change.

A fix for stock KSP 1.12: a few Harmony patches and a part module on every docking port. It is a mod of its own,
built on top of [KSP Community Fixes](https://github.com/KSPModdingLibs/KSPCommunityFixes), the base most players run.

> **When two vessels dock, KSP snaps one of them into line with the other at once.** A large vessel resting on the
> ground, a base on its anchor docked by a robotic arm for instance, swings around its root: its far end goes into the
> ground and explodes. This mod docks the two vessels where they stand, and lets you close the gap between the ports
> afterwards, at the speed you choose, while the physics moves what can move.

**How this was made.** The investigation and the code were written with Claude, Anthropic's AI assistant. Everything
here was reviewed and validated by a human — me. I am saying so up front, because contributions made with an AI
deserve a closer look than others, and because some people would rather stop reading here. The stock code involved
is named and quoted in these pages; the part module, which moves the joint between the ports, is the part that
deserves the closest look.

## Why it matters

Two ports dock as soon as they come close enough and nearly in line: a few centimetres apart, a few degrees off. The
game then closes that gap in one go, by moving a whole vessel, and the smaller the gap it lets you dock with, the
harder docking gets:

- **A small angle at the ports is a large move at the far end of a vessel.** A few degrees turned around the root of a
  vessel tens of metres long moves its far end by a metre or more, into the ground for a vessel standing on it.
- **A vessel resting on the ground is not in the shape it was built in.** The game puts the moved vessel back in its
  built shape before docking it: the bend of a robotic arm or of landing legs under the weight goes away in the same
  instant.
- **An anchored part does not follow.** A part held to the ground by the game is moved with its vessel, then pulled
  back to its place at the next physics step, torn from the rest of the vessel.

## The culprit

`Vessel.GetDominantVessel` keeps the vessel of the highest type in place (a base before a lander, a lander before a
rover), then the heavier one. `ModuleDockingNode.DockToVessel` puts it back in its built shape, then turns the other
vessel around its root by the angle between the ports, and moves it so that the ports touch:

```csharp
// ModuleDockingNode.DockToVessel (KSP 1.12)
node.vessel.SetRotation(node.vessel.transform.rotation);
base.vessel.SetRotation(Quaternion.FromToRotation(nodeTransform.forward, -node.nodeTransform.forward) * base.vessel.transform.rotation);
base.vessel.SetPosition(base.vessel.transform.position - (nodeTransform.position - node.nodeTransform.position), usePristineCoords: true);
base.vessel.IgnoreGForces(10);
part.Couple(node.part);
```

`Part.Couple` then builds the joint between the ports on these poses. When the moved vessel is the base, the game
moves the base.

## The fix

- **Docking in place.** Around `ModuleDockingNode.DockToVessel`, the mod places the two vessels on their geometry with
  the ports at the gap the capture left, lets `Part.Couple` build the joints there (the game's own snap, its
  `Vessel.SetRotation` and `Vessel.SetPosition`, skipped), then puts every part back where it stood. Nothing moves; the
  joint between the ports is born at rest on the gap, and the vessel's geometry keeps it, so that a saved and loaded
  vessel comes back as it was.
- **Aligning the ports.** Both ports are highlighted in yellow and show an **Align ports** switch, like the release
  valve's, an **Alignment speed** (10 % of the gap per second by default) and how much is aligned. While the switch is
  on, the rest of the joint between the ports, and the geometry with it, moves from the gap the capture left to ports
  against each other, one way only: the joints pull the vessels after it, and what can move (an arm, suspensions)
  moves. At 100 %, the docking is the game's own, and the autostruts are built again on the aligned ports.
- **When the vessels cannot follow**, the ports lagging behind the alignment, the switch turns itself off rather than
  tearing the joints, with a message on screen.
- **Nothing goes through ports not aligned yet.** The resource transfer buttons are hidden between parts on either side
  of them, and a crew transfer does not offer the parts on the other side.
- Undocking at any point is the game's own undocking.

## Limits

- **Resources that flow on their own** (electric charge, and fuel through crossfeed) still go through ports not
  aligned yet: only the transfers the player starts are held back.
- **Two ports docked in place stay apart until aligned**, visibly so: a few centimetres and a few degrees.
- **A port docked in place on a part with several docking ports** cannot dock a second vessel in place before the first
  one is aligned: the second docking is the game's own.
- **Claws and the other ways of joining two vessels** (`ModuleGrappleNode`, KAS) are left to the game.

## Work in progress

What a player would see if this mod broke something, or what it was not checked with yet, and how to try it by hand,
with the mod and without:

- **Docking in orbit**: the two vessels should dock without a jolt, and the ports align when the switch is turned on.
- **Two rovers docked on a slope, port to port with no robotic part between them**: they should dock without moving,
  then align, and stand still once aligned, with no autostrut left pulling them.
- **A vessel on wheels docked to a base on the ground**: it should not bounce on its wheels at the docking.
- **A transfer of resources or of a Kerbal between the two docked vessels**: refused until the ports are aligned,
  allowed after.
- **Saving and loading** during the alignment and after it: the vessels should come back where they stood, and the
  alignment go on from where it stopped.
- **A vessel docking to itself**, two of its ports closing a loop, at launch or later: the mod leaves it to the game,
  which already docks the ports where they stand, but the ports then show no **Align ports** switch, and the gap the
  capture left stays.

## Install

Copy the `GameData\KSPFixDockingSnap` folder into the `GameData` folder of KSP. It needs
[Harmony](https://github.com/KSPModdingLibs/HarmonyKSP), as KSP Community Fixes does, and
[Module Manager](https://github.com/sarbian/ModuleManager).

**It needs [Physics Easing Fix](https://github.com/lhervier/KSP-Fix-PhysicsEasing).** After a docking, the game takes
the weight of the docked vessel away and brings it back over a few physics steps, to soften its snap: with nothing
moved, this only makes a vessel on wheels bounce. Physics Easing Fix skips it.

**It needs [Landed Shape Fix](https://github.com/lhervier/KSP-Fix-LandedShape) for vessels on the ground.** A vessel
docked in place keeps the gap of the capture in its geometry, not the bend of its parts under their weight: without
Landed Shape Fix, which brings a landed vessel back in the shape it was saved in, the game would load it in its built
shape, and a large vessel would jump at the next load as it does at a stock docking.

## Settings

`GameData\KSPFixDockingSnap\PluginData\settings.cfg` is read once, when KSP starts:

```
// How much the mod writes to KSP.log: Error, Warning, Info or Debug.
logLevel = Info
```

At `Info`, the mod writes a line each time two vessels dock (`docked in place, nothing moved`), and each time an
alignment ends or stops. At `Debug`, it also writes a line every 10 % of an alignment.

## Build

Set `KSPDIR` to the folder of a KSP install with Harmony in its `GameData`, then run `build.bat`: it compiles
`GameData\KSPFixDockingSnap\KSPFixDockingSnap.dll`. Installing is up to you.

## License

[MIT](LICENSE).
