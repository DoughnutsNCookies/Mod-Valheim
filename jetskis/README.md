# Quad's Jet Skis 0.3.1, Schuah build

Quad's Jet Skis (MIT, by HardHeadHackerHead, https://github.com/HardHeadHackerHead/valheim-mods, licence in
`LICENSE-JetSkis`) with three changes. 1: the speed limits are raised (FullSpeed up to 280 m/s (about 1000 km/h) instead of 40, Acceleration up to 60 instead of 20; the server needs this build too, or it holds FullSpeed at 40). 2: a jet ski never takes damage from hopping waves or crashes, and hopping
waves no longer play the boat's "hit the water" effect (the camera shake). 3: you no longer get thrown off at high speed: the jet ski moves metres per physics step, so its small onboard box could slip past the rider and the game dropped the controls; the rider and passenger now never count as leaving it. `schuah-jetskis.patch` is the whole
change against their commit 85772e7 (= release 0.3.1):

- `Things.cs`: `m_waterImpactDamage` 2 -> 0 and `m_minWaterImpactForce` 1e9, so a wave hop never counts as a water impact.
- `Patches.cs`: a prefix on `Ship.OnTriggerExit` ignores the exit for the jet ski's rider and passenger.
- `JetSki.cs`: `ImpactEffect.m_damageToSelf` is always false (was: true while ridden), so hitting rocks or the shore doesn't hurt it.

Install: replace `BepInEx\plugins\Quads_Lab-Quads_Jet_Skis\JetSkis.dll` in the Gale profile with `JetSkis.dll` here
(game closed). Gale puts the original back if it updates the mod. The change works in the game of whoever owns
the jet ski (normally the rider), so each player who rides needs it.

Build: clone their repo at 85772e7, `git apply schuah-jetskis.patch`, remove the `Microsoft.NETFramework.ReferenceAssemblies`
line from `mods/Directory.Build.props`, then from `mods`:

    dotnet build -c Release JetSkis -p:ManagedDir=<server>\valheim_server_Data\Managed -p:BepInExDir=<Gale profile>\BepInEx -p:DeployToGame=false -p:FrameworkPathOverride=<same Managed> -p:AutomaticallyUseReferenceAssemblyPackages=false

