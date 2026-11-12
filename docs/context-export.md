# Export code for an AI conversation

`scripts/gc-context.py` uses the installed Git Copy (`gc`) command to collect code, then writes UTF-8 Markdown parts capped at 50,000 bytes each, including Markdown framing. It needs Python 3.11 or newer and `gc` on PATH. It uses the OS temporary folder by default and prints the full paths of the parts.

On the original Linux workstation, the `gc-context` command is installed as a link to this script. For example, `gc-context /home/os/GitHub/sa/sa-inbetween/src` works from any directory. On another machine, use the Python commands below.

Collect a specific folder, without changing your working directory:

```sh
python3 /home/os/GitHub/sa/scripts/gc-context.py /home/os/GitHub/sa/sa-inbetween/src
```

Collect portable source plus Unity Runtime and Editor code, excluding tests, samples and build/cache folders:

```sh
python3 /home/os/GitHub/sa/scripts/gc-context.py /home/os/GitHub/sa/sa-inbetween --unity
```

Collect those folders across the SA submodules:

```sh
python3 /home/os/GitHub/sa/scripts/gc-context.py /home/os/GitHub/sa --unity --submodules
```

Pick a single file or your own folder filters:

```sh
python3 scripts/gc-context.py sa-inbetween/src/SA.Inbetween.Engine/Kernels.cs
python3 scripts/gc-context.py sa-inbetween --paths src unity/com.sa.inbetween.sa/Editor
```

Choose another byte cap or an explicit new/empty output directory:

```sh
python3 scripts/gc-context.py sa-inbetween/src --max-bytes 50000 --output-dir /tmp/inbetween-context
```

The folder contains `context-001.md`, `context-002.md`, etc., and `manifest.json`. Attach or paste the Markdown parts in numbered order. The manifest records the source byte ranges and hashes. The helper verifies that extracting the payloads recreates the complete collected export. Each part wraps its payload in a Markdown fence longer than any backtick sequence inside it, so a part can safely continue an exported code block. Large lines are split only at UTF-8 character boundaries.

The helper retains `gc`'s discovery rules and configured file limits. It selects `.cs` by default; use `-e cs,asmdef,shader,hlsl,compute` for additional source types. `--paths` filters are relative to the target folder. `--submodules` visits initialized registered submodules and does not fetch anything.

On Windows, use the Python launcher and your Windows checkout path:

```powershell
py -3 C:\src\sa\scripts\gc-context.py C:\src\sa\sa-inbetween --unity
```

On macOS, use `python3` with your checkout path. File output does not require a clipboard session. Windows and macOS execution has not been measured on this machine.

This helper works with the currently published `gc` executable. Native support for explicit roots, submodules, strict size splitting and automatic temporary output is tracked in [GC issue 11](https://github.com/IAFahim/GC/issues/11).
