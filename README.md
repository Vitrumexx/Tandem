# Tandem

Claude Code inside the Unity Editor, built for working **at the same time** as your agents.

Tandem adds a dockable chat window to Unity. Each agent you create is a real Claude Code session that sees and edits the open project through a bridge built into the package. While agents work, you keep working: Tandem tracks who is touching what, stops agents from overwriting your edits (and each other's), and keeps every agent's changes in a separate list that you can revert without touching your own work.

Russian quick start: [README.ru.md](README.ru.md)

## What you get

- **Chat window in the editor** - `Window > Tandem`. No alt-tabbing to a terminal.
- **Several agents at once** - each agent has its own tab, conversation, and list of changes.
- **Live scene access** - agents create, move, inspect and delete GameObjects, add and configure components, create materials and prefabs, read the console, and take screenshots of the scene to check their own work.
- **Ownership instead of collisions**
  - Objects you select or edited recently, and files you saved recently, belong to you. An agent that tries to change them gets a `CONFLICT` answer, skips that part, and tells you at the end.
  - Everything an agent is working on belongs to that agent until its turn ends, so two agents cannot fight over the same object or file.
- **Separate history** - agent edits do not go into your Undo stack, so `Ctrl+Z` only ever undoes *your* actions. Agent changes are listed under **Changes** and can be reverted one by one or all together. Reverting skips anything you changed afterwards.
- **Survives recompiles** - agents run outside the editor process. When you save a script and Unity reloads, the chat reconnects and the agent carries on.

## Requirements

- Unity 2021.3 or newer (developed and tested on 2022.3).
- [Claude Code](https://code.claude.com/docs) installed and signed in. Run `claude` in a terminal once and finish the login. Tandem uses your existing Claude Code login; it does not ask for an API key.
- Windows, macOS or Linux editor.

## Install

1. In Unity open `Window > Package Manager`.
2. Press `+` and choose `Add package from git URL...`.
3. Paste:

   ```
   https://github.com/Vitrumexx/Tandem.git
   ```

4. Open `Window > Tandem`.

To pin a version, add a tag: `https://github.com/Vitrumexx/Tandem.git#v0.1.0`.

## First run

1. Open `Window > Tandem` and dock it where you like.
2. The status line at the bottom should say `Claude Code: found`. If it says `NOT FOUND`, open **Settings** in the window and put the full path to the `claude` executable into **Claude Code path** (`where claude` on Windows, `which claude` on macOS/Linux).
3. Type a task and press Enter, for example: `Create a test arena: a 20x20 floor, four walls and a few crates. Put everything under one root object.`
4. Keep working. Select or edit anything you like; the agent will route around it.
5. Press **Changes** to see what the agent did, revert parts of it, or accept it with **Keep all**.

Press `+` in the tab bar to add another agent and give it a different task.

## How working in parallel behaves

| Situation | What happens |
| --- | --- |
| You select or edit an object while an agent wants to change it | The agent's tool call returns `CONFLICT`. The agent leaves the object alone and reports it. |
| You saved a script a moment ago and an agent wants to edit it | The edit is refused for the protection period (3 minutes by default). |
| Two agents go for the same object or file | The first one owns it until its turn ends. The second gets `CONFLICT`. |
| An agent deletes an object | It moves to a hidden trash and can be restored from **Changes** until you press **Keep all** or enter Play mode. |
| You press `Ctrl+Z` | Only your own actions are undone. Agent work is not in your Undo stack. |
| You revert an agent change you have since edited | That entry is skipped and marked, your edit stays. |
| Scripts recompile mid-task | Tools are unavailable for a few seconds, then the agent continues. |

Ownership is shown under **Changes > Owned right now**. Use **Release** to hand something of yours back to the agents early.

## Settings

Open **Settings** in the Tandem window.

| Setting | Default | Meaning |
| --- | --- | --- |
| Claude Code path | empty | Empty means find `claude` automatically. |
| Model | empty | Optional model alias or name passed to Claude Code. |
| Keep my edits protected (s) | 180 | How long your edits keep an object or file off limits for agents. |
| Bridge port | 47810 | Local port of the editor bridge. The next free port is used if it is taken. |
| Selected objects are off limits for agents | on | Treat your current selection as yours. |
| Agents may edit project files | on | Lets agents create and edit scripts and other text assets. |
| Agents may save scenes | off | Saving also writes your unsaved changes, so it is opt-in. |
| Agents may run shell commands | off | Shell commands bypass file protection. Leave off unless you need it. |

## How it works

- Each message starts `claude -p` (Claude Code's non-interactive mode) as a separate process in the project folder and resumes the agent's session. Output is streamed into the chat window.
- The package runs a small MCP server inside the editor on `127.0.0.1`. Each agent gets its own access token, which is how Tandem knows which agent is calling a tool.
- File edits made with Claude Code's own tools pass through a hook that checks ownership before the write and records a backup for **Revert**.
- Scene edits are applied through the Unity API on the main thread, never by rewriting scene files on disk, so your unsaved scene changes are never reloaded away.
- Working data lives in `Library/Tandem` inside your project and is never committed.

## Limits of this version

- One person per project. Real-time co-editing between several people is not part of this version.
- Agents do not see unsaved text in your code editor. Save a file to protect it.
- Object ids are valid for the current editor session. If you reload a scene, agent change lists for that scene can no longer be reverted.
- Reverting does not undo changes inside prefab assets or imported asset settings.
- Running several agents uses your Claude usage limits proportionally faster.

## Uninstall

Remove the package in Package Manager and delete `Library/Tandem` from the project.

## License

MIT. See [LICENSE](LICENSE).
