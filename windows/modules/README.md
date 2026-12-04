# PawnIO modules

`IntelMSR.bin` and `AMDFamily17.bin` are the official signed builds of two PawnIO modules,
unmodified, from the PawnIO.Modules release 0.2.12
(https://github.com/namazso/PawnIO.Modules/releases/tag/0.2.12, `release_0_2_12.zip`,
SHA-256 09698897ce19b92f1043a2e322cfcf0b1fe823e0b576971b178a65244fb0af9d).

They are licensed under the GNU LGPL 2.1 (`COPYING`, from the same release). Their source is
https://github.com/namazso/PawnIO.Modules (`IntelMSR.p`, `AMDFamily17.p`).

tempwatch embeds them and hands them to the PawnIO driver, which must be installed separately
(https://pawnio.eu). tempwatch talks to the driver only through its device I/O control interface.

    IntelMSR.bin     30a5a302283de1e080dfee99e686eca91d7e53e911095cb91a320fb961f1ce12
    AMDFamily17.bin  dae74615761b78bdf064dfb3e136252ddcc6fc727d88f14738d0e5800d427a91
