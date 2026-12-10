ldn_mitm (https://github.com/spacemeowx2/ldn_mitm) by spacemeowx2 and contributors - GPL-2.0.

<version>/exefs.nsp (with its on/off switch: ldnmitm_config.ovl overlay and ldnmitm_config.nro app) is ldn_mitm built for that Atmosphere release by tools/build-ldn-mitm.sh in ShinyForge's source:
ldn_mitm 1.25.1 (commit 9a2639e) with two changes - Atmosphere-libs moved to the release's commit, and the system HID
service (0100000000000013) is never mitm'd (it crashes HOS 22.5.0+; same fix as mushawattana/ldn_mitm-ams112).

1.12.2: Atmosphere-libs 75c688910baf76c0f5e62a3a7fe90bc0dc7f70a1, libnx b156b4774fb2df7b93402169509266da7547fc4c.
Source: the repositories and commits above plus tools/build-ldn-mitm.sh. ShinyForge copies it onto the Switch's SD card
(atmosphere/contents/4200000000000010) only when the Switch runs that exact Atmosphere version.
