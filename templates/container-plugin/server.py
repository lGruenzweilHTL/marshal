"""A container plugin for Marshal: an MCP server with one tool, served over streamable HTTP."""

import random

from mcp.server import MCPServer

mcp = MCPServer("dice")


@mcp.tool()
def roll(sides: int = 6, count: int = 1) -> list[int]:
    """Roll dice and return every result. At most 20 dice with 2 to 100 sides."""
    if not 2 <= sides <= 100 or not 1 <= count <= 20:
        raise ValueError("Use 1 to 20 dice with 2 to 100 sides.")
    return [random.randint(1, sides) for _ in range(count)]


if __name__ == "__main__":
    # Reachable only inside the Compose network; see compose.yaml.
    mcp.run(transport="streamable-http", host="0.0.0.0", port=9000, stateless_http=True, json_response=True)
