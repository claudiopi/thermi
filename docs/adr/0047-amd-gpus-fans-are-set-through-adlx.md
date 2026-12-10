# 0047. AMD's newer GPUs' fans are set through ADLX, once the person agrees

**Status**: Accepted by the owner on 2026-12-10, for spec 019's R13 and R25: every card ADLX tunes, the person's tuning reset only after asking once per card and never by an agent, a curve with its ramp that may outlive a restart, and the way back at the next sign-in when nobody is signed in.

## Context

Spec 019 sets what FanControl sets, an AMD card's fans included (ADR 0044). LibreHardwareMonitor drives an AMD cooler only through ADL's Overdrive 5 call, which does nothing on AMD's newer cards. FanControl drives those through ADLX, AMD Device Library eXtra, AMD's library that supersedes ADL. What reading ADLX's SDK and FanControl's notes showed, on 2026-12-09:

| Fact | What it means for thermi |
| --- | --- |
| The SDK is MIT. Its runtime, `amdadlx64.dll`, comes with AMD's display driver, in System32. | thermi ships nothing of AMD's. It calls the driver's own copy, as it does `atiadlxx.dll`. |
| A card says itself whether ADLX tunes its fan: `IsSupportedManualFanTuning`, then a list of fan tuning states. FanControl's ADLX plugin names the RX 5000, 6000 and 7000. | The line is what the card answers, not a family. |
| The fan is a short curve of points, each a temperature and a speed in %, within ranges the card gives. The card's firmware runs that curve against its own temperature. Zero RPM is a switch of its own. | A duty is written as a curve. A curve can carry a safety ramp the card keeps on its own. |
| A curve is kept by the driver, not by the process that set it. FanControl's plugin writes the card's curve back when FanControl exits. | Every way out writes back what was found; a death leaves thermi's curve applied. |
| While AMD Software's one-click automatic tuning is on, a fan write answers `ADLX_RESET_NEEDED`. The only way through is `ResetToFactory`, which resets the card's automatic tuning, GPU clocks and voltages, VRAM, power and fan tuning. Otherwise a fan write switches AMD Software to manual "Custom" tuning. | thermi never resets a person's tuning on its own. It asks first. |
| From ADLX 1.4, which also brings the card's default fan states, ADLX runs in a service, GPU tuning included, but only while a person is signed in at the PC. At sign-out every call answers `ADLX_ORPHAN_OBJECTS` until ADLX starts again at the next sign-in. In session 0 it cannot share ADL's context, but ADL and ADLX may live in one process. | The GPUs' child, as SYSTEM, can call it, beside LibreHardwareMonitor's ADL, with ADLX's own start. With nobody signed in it can neither set nor give back. |
| ADLX is C++ interfaces, with C structs of function pointers for each. AMD's C# binding is a SWIG build of a C++ DLL, a sample to build, not a package. | thermi calls the C layout through function pointers. CsWin32 cannot generate it. |

## Decision

**A card ADLX tunes is set through ADLX alone, in the GPUs' child.** The child loads `amdadlx64.dll` from System32, as ADR 0027 loads every vendor library. It asks `ADLXQueryVersion` for 1.4 or later and starts ADLX with `ADLXInitialize`. A card is offered where `IsSupportedManualFanTuning` says yes and its fan tuning states read. LibreHardwareMonitor's Overdrive 5 control never touches such a card, so it has one writer, nor any AMD card ADLX has not answered for yet, but one handed over whose mark says Overdrive 5 held it, which stays that call's while the child runs. Its check that moves a cooler runs only once ADLX has answered, on cards it cannot tune: until then an AMD card waits for that check, as before, and the check waits too. The host holds a card ADLX tunes only with the found state its mark keeps, and the child writes it only from a line that carries that state. A driver older than ADLX 1.4 lists the card with why: "Update AMD's driver".

**The first curve on a card asks the person.** The page asks before thermi first holds the card, and says what changes. Where the card's automatic tuning is on, every tuning of the card in AMD Software goes back to its factory values; otherwise AMD Software shows its tuning as Custom. A yes is kept in `fans.json` under the card's id, and only then may the service call `ResetToFactory`, once, for that first write. A network logon cannot give the yes, nor can an agent: `fans full` leaves a card with no yes on its own control. A later `ADLX_RESET_NEEDED` means the person turned automatic tuning on again. The card is then let go as taken by another program, writing nothing, and its next curve asks again.

**A duty is a curve that keeps the safety ramp.** The child writes each duty as the card's curve: every point at least the duty, and at least ADR 0044's safety ramp at its own temperature, from the floor at the card's limit less 15 °C to 100 % at its limit. The floor is the card's own lowest speed. Zero RPM is off while thermi holds the card, as thermi never stops a fan. A write goes out only when the curve changes, at most once a second. So a card left holding thermi's curve still speeds up as it heats, whatever happened to thermi.

**Every way out writes back what was found.** Before its first write the service marks the card held in `fans.json`, with the curve and the Zero RPM state it found, as Linux's mark keeps `pwmN_enable` and `pwmN`. The way back writes them again, checked by `IsValidFanTuningStates`. Where the found curve is missing or not valid, the card's own default states are written, from `IADLXManualFanTuning1`. Never `ResetToFactory`, which would take the person's other tuning. R24's ways out hold as they are:

- **The child's dead-man switch** gives back every held card with no duty from the host for 5 s, or its pipe broken.
- **One writer at a time**: a replacement hands the cards over as it does NVIDIA's coolers.
- **A death**, the child's or the host's, starts the give-back child. It opens ADLX alone, not LibreHardwareMonitor, writes each marked card's found values, which the host sends it, and exits.

**Nobody signed in: the curve holds, and the way back waits.** The child loads the library and asks its version as it opens, which starts nothing, and starts ADLX at the host's first line, so once fan control is on or a cooler goes back, at or after the first sign-in at the PC. It holds no AMD card before. At a sign-out of the last such session, the service gives every held card back while ADLX still answers. A give-back that meets `ADLX_ORPHAN_OBJECTS` keeps its mark, and the card keeps thermi's curve with its ramp. At the next sign-in, the child writes the found values back before anything else. Unlike a board fan's, the mark of an AMD card outlives a restart: the driver may keep the curve across one, so the mark is cleared only once the card reads back its found values.

**A curve read back unlike thermi's last is someone else's.** The child reads the curve back after each write, and on each line from the host while it holds the card, once a second, rather than on ADLX's tuning-changed event: a second catches the same changes, it catches one made while a child is replaced, which the new child's event would miss, and the event would need a native callback, which thermi's calls declared by hand do not take. A curve that differs, as AMD Software's own edit, or its restore of defaults after a driver reset, is never fought. The card is let go, writing nothing, its mark cleared and the card marked taken, as R11 has it.

**The calls are declared by hand, few, and listed.** thermi loads the library with .NET's `NativeLibrary`, takes its three exports and calls each interface's slots through unmanaged function pointers. The slots are the ones the decision names, with `QueryInterface`, `Release` and the lists' `Size` and `At`, as ADLX's C headers lay them out. ADLX promises its interfaces never change. `RepoRulesTests`' rule on calls declared by hand gains a list for Windows projects, as Linux's and the Mac's have, that names `amdadlx64.dll` with why. It also catches `NativeLibrary` in a Windows project for any library not listed. `THIRD-PARTY-NOTICES.md` lists the ADLX SDK's MIT license, as the layout is translated from its headers.

## Rejected

- **ADL's Overdrive 8 calls**: LibreHardwareMonitor already loads ADL, and its calls are plain C. But AMD now says ADL is superseded by ADLX. It is the same driver feature, so the same reset of the person's tuning would hold. Its calls would be declared by hand all the same, and AMD documents neither the default states nor its use in a service for it.
- **Leaving RX 6000 and later out**: most AMD cards sold since 2020. FanControl sets them, and its reach is the bar the owner set (ADR 0044).
- **A native helper of thermi's own**, as AMD's C# sample, a SWIG binding built into a C++ DLL, and FanControl's wrapper are: it needs the C++ build tools on every PC that builds thermi, and one more binary to build for x64 and Arm64, sign and trust. ADRs 0010 and 0027 refused one for the same cost. FanControl's wrapper also carries no license.
- **`ResetToFactory` as the way back**: it is the one call that brings back the card's own fan control whatever was found, but it takes every other tuning of the person's with it.
- **A process of thermi's in the person's session**, AMD's way for a service before ADLX 1.4: one more process to start and trust, for what 1.4 gives in session 0.

## Consequences

- An AMD card's fans are set as an NVIDIA card's are, but the person agrees once per card. A person who uses AMD Software's automatic tuning loses it the first time, and is told before.
- A card is held only while someone is signed in at the PC. A crash or a sign-out leaves thermi's curve, never under the ramp, until the next sign-in writes back what was found.
- AMD Software may still show its tuning as Custom after thermi gives the card back.
- A dozen function-pointer slots are a layout nobody checks but ADLX's headers. Every write is checked by its result and read back, and the tests' fake of ADLX answers as the real one does, `ADLX_RESET_NEEDED` and `ADLX_ORPHAN_OBJECTS` included.
- Neither test PC has such a card. What only a card shows, a curve across a restart and a driver reset, is the hardware report's item "A board's or a GPU's fan control", and a release check for a person with one.
- What to watch: `ADLX_RESET_NEEDED` and `ADLX_ORPHAN_OBJECTS` in the child's log, and each new ADLX version in AMD's driver.

## What it replaces in earlier ADRs

- `docs/adr/0044-fans-are-set-by-the-sensor-service-within-limits-it-keeps.md`: "AMD's go through LibreHardwareMonitor's Overdrive 5 call only where a cooler's read-back shows it follows" holds only for cards ADLX cannot tune. "From RX 6000 on they need AMD's ADLX library ... a later ADR decides it" becomes this ADR: every card ADLX tunes, after the person agrees. "A mark of an earlier boot is cleared, writing nothing" holds for every fan but an AMD card's held through ADLX.
- `docs/adr/0027-the-gpus-are-read-in-a-process-of-their-own.md`: the GPUs' child also loads `amdadlx64.dll`, from System32, and starts ADLX at the host's first line, once fan control is on or a cooler goes back, at or after the first sign-in at the PC.
- `docs/adr/0025-a-resetting-gpu-is-left-alone.md`: an AMD card that rests gets no ADLX write. The card keeps its curve, with its ramp, until the child reads it again.
