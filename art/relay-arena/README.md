# Relay Arena Art: source-only preview

This optional Unity Editor package contains the original geometry and material values for six arena props: radio station, bridge, supply crate, pine, cliff outcrop and rock. It does not include the complete 3D replay/viewer, any release build, third-party model, any production information, or other local platform features. The full version needs a separately integrated 3D observer baseline that is not present on the public Git branches.

Copy Assets/Editor/RelayArenaArtPreview.cs into an isolated Unity 6000.6 project, open Tools > Relay Arena Art > Generate Preview Prefabs, then view the generated prefabs in Assets/RelayArenaArtPreview/Prefabs. The generator uses Unity primitive meshes and shared materials. It creates a dedicated folder, not replacing the project's game prefabs. The same six geometry definitions were built into the local WebGL replay. This package adapts only its Unity Editor menu, namespace, and output folder.
