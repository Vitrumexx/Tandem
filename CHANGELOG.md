# Changelog

## 0.1.0

- Chat window in the editor with one tab per agent.
- Agents run as Claude Code sessions outside the editor process and survive script recompiles.
- Built-in editor bridge with tools for the scene hierarchy, GameObjects, components, materials, prefabs, the console and scene screenshots.
- Ownership of objects and files between the user and any number of agents, with conflict reporting instead of overwriting.
- Per-agent change list with selective revert that never touches the user's Undo history.
