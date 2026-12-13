# KAnim Studio MCP

`KAnimGui.Mcp` is the headless MCP server for KAnim Studio. It is kept in a
separate executable so the desktop UI can continue to run independently while
MCP clients launch this process over stdio.

The headless server supports animation authoring, PNG frame previews and
KAnim export. Use Studio's built-in server for live editing. Both hosts keep
diagnostic logs on stderr so stdout remains reserved for MCP JSON-RPC messages.

For a stricter local integration, set `KANIM_MCP_ALLOWED_ROOTS` to a
path-separator-delimited list of directories before launching the server. Input
files and export directories must then remain inside those roots. A disk root
is never accepted as an export directory.

`mcp-server.example.json` shows the shape expected by MCP clients. Replace the
executable path and allowed roots for the local machine before using it.

See `MCP.md` for the complete launch instructions and tool inventory.
