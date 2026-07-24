# KAnim Studio MCP

`KAnimGui.Mcp` is the headless MCP server for KAnim Studio. It is kept in a
separate executable so the desktop UI can continue to run independently while
MCP clients launch this process over stdio.

The server is being introduced in small, verifiable stages. The host keeps
diagnostic logs on stderr so stdout remains reserved for MCP JSON-RPC messages.
Tools are added in subsequent commits.
