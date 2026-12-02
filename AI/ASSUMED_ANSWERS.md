# Assumed answers (2 Dec 2026)

The user asked me to settle the open "Ask Brad" questions by common sense rather than wait for Brad. These are **assumptions, not Brad's answers**. They come from the TSW 375/3 cab photo (cab powered, nothing moving) and ordinary EMU behaviour. If Brad later says otherwise, his answer wins and the line here is changed.

Rules the user gave on 2 Dec (from their own knowledge of the real cab, treated as settled): the Line lamp, the MCB/ADD lamp and the TPWS brake demand lamp (first three rows below, marked **user**).

Brad's real answers so far (unchanged): door rule, the blue interlock lamp rule, handle notches, Brake hold only below 3 mph, needles waver only rarely, and every 375 has an anti-ice button (WhatsApp, 2 Dec).

| Question | Assumed answer | Why / where it shows up |
|---|---|---|
| When does the Line lamp light? (**user**) | Lit while there is power from the shoe or pantograph, through to power being available for the motors and electrics. Off otherwise. | Needs a sim signal for line/traction supply available; derived on the PC from the nearest signals if the dump shows none. |
| When does the MCB/ADD lamp light? (**user**) | Lit when the MCB is disconnected (open) and there is no power on the line. Off otherwise. | Same: from the sim's MCB state and line-supply signals; derived on the PC if needed. |
| TPWS brake demand lamp (**user**) | Lit only when TPWS is actually in brake demand mode. Never otherwise. | Already mapped to `bIsBrakeDemand_TPWS` in TSW; matches. |
| Fault acknowledge button and lamp | Button acknowledges a train fault (the sim's own fault reset if it has one, otherwise no sim function). Lamp lit while a fault is active, steady, not flashing. | Common sense. Mapped from the dump if the sim exposes it. |
| What is TSO for | Train stop override: press to override a TPWS brake demand. Lamp lit while the override is active. | Matches TPWS use and the existing mapping. |
| Dial lights | On when the cab is powered, off when it is not. The Settings tick box still lets the user switch them. | Lit in the photo. Already built. |
| Hazard button (**user**, 2 Dec) | Latching on the real cab. In Classic on the Armstrong 375 (AP) hazards may be a keyboard hotkey only, so there is probably no controller to map (none in the 375AP list). Neither sim is known to expose one to the app, so for now it does nothing in the sim. Sending the hotkey from the PC is possible later but not built. | Real hazard buttons latch. |
| Wash button (**user**, 2 Dec, later) | No sim function: neither Classic nor TSW has a washer. The button stays on the desk and does nothing. | The user knows both sims. |
| Main reservoir (for the simulated m.r.) | Starting guess for a typical EMU: sits at 7.5 bar when ready (Brad, 2 Dec, in chat: the main res pipe should be 7.5 bar); the cut-in 7.2 and cut-out 7.8 around it are my guess, as are the build time and dips. Brake release needs at least 6.5 bar (Armstrong manual). Builds in about 90 s, dips a little on a heavy brake application and recovers within a minute, bleeds off slowly with the key out. | Only a first guess. To be fitted from the Classic recording of the Armstrong add-on. |
| Anti-ice button | On every 375, on the desk, no sim function. In the TSW photo it is a black rotary switch with an amber lamp under the brake gauge. | Brad (WhatsApp). Not built yet: the user wants Brad's voice note transcribed first. |

Still needs Brad (cannot be settled by common sense): the scan of the power/brake handle.

Checked the Armstrong APC375EP manual (https://armstrongpowerhouse.com/free_download/manuals/APC375EP_Manual.pdf, keyboard controls on p. 8, 2 Dec): it lists no key for hazard lights, wash or anti-icing, so the hazard hotkey question stays open. To be confirmed later in Classic with a Record (user: "confirm it later"). The same table is a handy cross-check for other controls (for example Y = DRA, N = depot whistle, L = cab light, U and O = door release left and right, E = DVD reset, Numpad Plus = brake hold).
