# Survivor Forge 0.1.0 (experimental)

Independent BepInEx 5 development plugin for Risk of Rain 2; not a custom survivor.
Target references follow the existing Riftwalker project (RoR2 1.5.0-r.1 references; installed game reported as 1.5.1#1252). Runtime compatibility unverified.

## Test
1. Download the SurvivorForge artifact from the Build Survivor Forge Actions run on the survivor-forge branch.
2. Put plugins/SurvivorForge in a separate BepInEx test profile (inside BepInEx/plugins).
3. Launch to the main menu; press F8. Do not use in multiplayer or active runs.
4. Load Commando as base, Loader as donor. Check the model preview, orbit and toggle renderers.
5. Select a donor renderer/material submesh, select a bone and click Attach selected donor. Adjust XYZ position, rotation and scale. Hide unwanted base renderers. Try material tint.
6. Export OBJ + MTL + recipe. Locate BepInEx/SurvivorForge/<timestamp>/ and open the OBJ locally in Blender. Send focused error logs if anything fails.

## Scope
- Base model clone preserves stock skeletal hierarchy in the preview. Donor pieces are rigid baked meshes, not transferred skin weights.
- Existing renderer boundaries and material submeshes are selectable; no arbitrary polygon cutting or auto-body-part segmentation yet. Some renderer/submesh groups contain multiple unrelated body parts.
- OBJ contains posed geometry, UVs, normals, basic material colors and best-effort diffuse PNGs; JSON records source and transforms, but replay/import and full skin/animation export are not implemented.
- Stock game shaders, normal maps and emissive effects are not reproduced by OBJ. No skin or model asset redistribution; keep exports local to your licensed installation. Do not upload extracted proprietary assets to public repositories.
- Some static meshes may not be CPU-readable; export reports the failing mesh rather than silently omitting it.
- No animation preview, welding, retopology, automatic rig transfer, recipe reload, or publishing of custom survivors in this version.
- Development-only preview; does not modify original prefabs or other mods.

## Next
Add connected-component/triangle-region picking and seam controls, recipe reload, per-slot materials and emissions, skeletal export including skin weights/bind poses, animation preview, then an adapter for custom survivors.
