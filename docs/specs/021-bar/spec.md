# 021. thermi in a status bar

**Status**: done

**Budget**: 9 .NET and 0 page cases

A tester on Hyprland asked for thermi "inside Waybar". It took a script: `thermi-cli watch` fed through `jq`, behind a `sleep infinity` so the watch did not end as Waybar gave it no stdin, with values unrounded and in no overlay's format. Its owner asked on 2026-12-20 for thermi to do that itself ("podemos agregar eso en thermi para que no haya que hacer eso"). `thermi-cli bar` prints, once a second, an overlay as it shows now, in the shape Waybar's custom module reads, colored by its thresholds through CSS, and outlives both the service and its own stdin. `--plain` prints the text alone, for bars that read plain lines.

## Requirements

### The line

- R1. `thermi-cli bar [--overlay n]` prints one line a second, a JSON object in the shape of Waybar's custom module with `"return-type": "json"`: `text`, `tooltip`, `class`, `alt` and the contract's `schema`. It validates against `docs/agents/schema/bar.schema.json`, made from its record.
- R2. `text` is overlay n, from 0 and the first by default, as it shows now: its pills in its order, each its label and then its values as the overlay writes them, with their units, decimals, regional number format, temperature unit, language and tag, and an item's minimum, maximum, average or smoothing over what this process read since it started; the pills apart by two spaces. What the overlay leaves out it leaves out: an item shown only on alert while normal, one of frames while no game plays, one this PC does not report. Where overlay n does not exist, as after the person deleted it, it shows the first, and where there is none, nothing.
- R3. `class` and `alt` say the worst level of the items shown, by their thresholds: `critical`, `warning` or `normal`; `stopped` while the service gives no data.
- R4. `tooltip` holds each item shown on a line of its own, its name as the settings window names it, then its value, and its level while it is at warning or critical.
- R5. `text` and `tooltip` escape `&`, `<` and `>`, since Waybar reads them as Pango markup.
- R6. The settings are read again for each line, so a change shows on the next. A settings file that cannot be read shows the overlay's error after the items, at critical, as the overlay does.

### Living in a bar

- R7. While the service is stopped or its data stops coming, the line says the sensors stopped, as the overlay's pill does, beside the items that read only what the OS says, with `class` `stopped`; the command keeps asking the service, with a stopped line for each ask it does not answer, and the overlay's line comes back when the service does.
- R8. It never reads stdin: given none, or closed, it goes on. It ends, with 0, when whoever reads its stdout closes it, and as any process on a signal.
- R9. `--plain` prints `text` alone, unescaped, a line a second, for bars that read plain lines, as polybar's `tail` and i3blocks' `persist`.

## Design

| Where | What |
| --- | --- |
| `src/Thermi.Core/Bars` | `BarLine`: the line from the settings, the overlay asked for and the tray's input, built on `ThermiMark.Overlay`, the overlay's own scene, so the two cannot differ; written as Waybar's JSON or plain. Its record is in the agents' JSON context and `AgentSchemas`, so its schema is written with the others. |
| `src/Thermi.Cli/Agents` | The loop, in `AgentCommands` beside `watch`'s: a feed of its own as `watch` takes, an `ItemHistory` from the process's start, the settings read each second, a stopped line and a new feed when the service goes quiet, and the end when stdout closes, which it learns only from stdout's own handle, as each host hands it to `AgentRun.Output`: .NET's console stream drops a write to a pipe whose reader is gone. |
| `src/Thermi.Cli/Commands` | `bar`'s arguments, in a file of its own as `fans`' are, and the looks' moved to one of theirs to make room; the MCP server serves no `bar`, as it serves no `watch`. |
| `docs/agents/README.md`, `src/Thermi.Linux/README.md`, `README.md` | The command, and Waybar's module to copy, with polybar's and i3blocks' plain lines. |

**An overlay for the bar.** No list of ids: the overlay is the layout. A person who wants the bar to show other items than their overlay makes an overlay for it in the settings window and hides it.

**Other bars.** eww's `deflisten` reads the JSON line as it is, as Waybar does; polybar, i3blocks and others that show a line as text take `--plain`, which carries no level. thermi supports no bar beyond these two shapes.

**Rejected:** a `--waybar` format for `watch`. A watch ends when its stdin closes and when the service goes quiet, as the agents that read it rely on (`docs/agents/README.md`); a bar needs the opposite, and its line is the overlay's text, not a read's values. Also rejected: a control in the settings window that writes Waybar's config, which is the person's file.

## Acceptance

The steps are in `acceptance.json`; the work is in `tasks.md`.
