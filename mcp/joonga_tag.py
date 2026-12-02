# /// script
# requires-python = ">=3.10"
# dependencies = ["mcp==1.30.0"]
# ///
"""Joonga Tag's local MCP server. Start with uv run --script joonga_tag.py."""
import json
import os
import socket
import struct
import sys
from pathlib import Path
from typing import Literal

from mcp.server.fastmcp import FastMCP

server = FastMCP("Joonga Tag", instructions="Use the running desktop workspace. Edits are drafts until Save Changes in Joonga Tag.")


def request(tool: str, **arguments):
    root = Path(os.environ["LOCALAPPDATA"]) if sys.platform == "win32" else Path.home() / "Library/Caches"
    try:
        session = json.loads((root / "Joonga Tag" / "mcp-session.json").read_text(encoding="utf-8"))
        payload = json.dumps(dict(tool=tool, token=session["token"], **arguments)).encode()
        if len(payload) > 65536:
            raise ValueError("Request exceeds 64 KiB.")
        with socket.create_connection(("127.0.0.1", session["port"]), timeout=5) as connection:
            connection.sendall(struct.pack("!I", len(payload)) + payload)
            with connection.makefile("rb") as reader:
                response = json.load(reader)
    except (OSError, KeyError, json.JSONDecodeError) as error:
        raise ValueError("Open Joonga Tag and enable Settings → AI access for this session.") from error
    if "error" in response:
        raise ValueError(response["error"])
    return response["result"]


@server.tool()
def get_workspace(offset: int = 0, limit: int = 100) -> dict:
    """List loaded media paths, selection, pending edits and workspace mode. Page through up to 200 paths at a time."""
    if offset < 0 or not 1 <= limit <= 200:
        raise ValueError("Use a nonnegative offset and a limit from 1 to 200.")
    return request("workspace", offset=offset, limit=limit)


@server.tool()
def get_metadata(path: str) -> dict:
    """Read cached tags and staged scalar edits for one loaded Metadata or Map file."""
    return request("metadata", path=path)


@server.tool()
def stage_metadata(paths: list[str], field: Literal["title", "description", "artist", "copyright"], value: str) -> dict:
    """Stage a descriptive field on 1–100 explicitly named, loaded media files. An empty value stages removal."""
    return request("stage", paths=paths, field=field, value=value)


@server.tool()
def stage_location(paths: list[str], latitude: float, longitude: float) -> dict:
    """Stage GPS coordinates on 1–100 loaded media files for review in the map."""
    return request("location", paths=paths, latitude=latitude, longitude=longitude)


@server.tool()
def set_workspace(mode: Literal["Metadata", "Map", "Transfer"]) -> dict:
    """Switch the visible desktop workspace."""
    return request("mode", mode=mode)


if __name__ == "__main__":
    server.run(transport="stdio")
