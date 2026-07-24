# KAnim Studio MCP

`KAnimGui.Mcp` is the headless MCP server for KAnim Studio. It is kept in a
separate executable so the desktop UI can continue to run independently while
MCP clients launch this process over stdio.

The server is being introduced in small, verifiable stages. The first stage
adds the .NET host and the official MCP C# SDK; tools are added in subsequent
commits.
