ldn_mitm (https://github.com/spacemeowx2/ldn_mitm) by spacemeowx2 and contributors - GPL-2.0.

<version>/exefs.nsp (with its on/off switch: ldnmitm_config.ovl overlay and ldnmitm_config.nro app) is ldn_mitm built for that Atmosphere release by tools/build-ldn-mitm.sh in ShinyForge's source:
ldn_mitm 1.25.1 (commit 9a2639e) with two changes - Atmosphere-libs moved to the release's commit, and the system HID
service (0100000000000013) is never mitm'd (it crashes HOS 22.5.0+; same fix as mushawattana/ldn_mitm-ams112).

1.12.2: Atmosphere-libs 75c688910baf76c0f5e62a3a7fe90bc0dc7f70a1, libnx b156b4774fb2df7b93402169509266da7547fc4c.
1.12.3: Atmosphere-libs 6a7cd000308f1db6598363505531c480d179b184, libnx b156b4774fb2df7b93402169509266da7547fc4c.
Source: the repositories and commits above plus tools/build-ldn-mitm.sh. ShinyForge copies it onto the Switch's SD card
(atmosphere/contents/4200000000000010) only when the Switch runs that exact Atmosphere version.

1.12.3-sbnet: Lusamine's SysBot.NET build of ldn_mitm (https://github.com/Lusamine/ldn_mitm, branch for_sbnet, commit 90378f6,
GPL-2.0; an older ldn_mitm base made for sys-botbase in Sword/Shield) for Atmosphere 1.12.3, with the same HID change, built by
tools/build-ldn-mitm.sh 1.12.3 6a7cd000308f1db6598363505531c480d179b184 b156b4774fb2df7b93402169509266da7547fc4c
https://github.com/Lusamine/ldn_mitm.git for_sbnet 1.12.3-sbnet. Being tried against Atmosphere crashes (bcat) during Max Lair;
ShinyForge's installer doesn't pick it yet.
