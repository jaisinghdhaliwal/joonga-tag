# Connect an AI assistant to Joonga Tag

Open the installed app, load your media, and go to **Settings → AI access**.
Enable **Allow local AI access for this session**. The assistant connects to
this running workspace, including files already selected and edits awaiting save.

1. Install [uv](https://docs.astral.sh/uv/getting-started/installation/) on the computer running Joonga Tag.
2. Click **Copy MCP Configuration** and add the copied server entry to your MCP
   client's configuration. If it already contains other servers, merge the
   `joonga-tag` entry into its existing `mcpServers` object.
3. Restart or reconnect the MCP client. Ask it to list the files open in Joonga Tag.
   The first connection uses uv to install the pinned MCP SDK into its cache.

For clients with a server setup form, choose **stdio** and enter the command
and arguments from the copied configuration. If the client cannot find uv,
give it the absolute path to the uv executable. Copy the configuration again
after moving the app. Enable access again after quitting and reopening it.

| Tool | What it does |
| --- | --- |
| `get_workspace` | Lists loaded paths, selection, pending status and current mode. Accepts an offset and page size of 1–200. |
| `get_metadata` | Reads cached tags and staged descriptive or GPS edits for one loaded Metadata or Map file. |
| `set_workspace` | Switches the desktop window to Metadata, Map or Transfer. |
| `stage_metadata` | Stages title, description, artist or copyright on 1–100 named media files. An empty value stages removal. |
| `stage_location` | Stages latitude and longitude on 1–100 named media files. |

For example, ask “Show the camera and lens for the selected photos,” or
“Stage the title *Geneva waterfront* on the selected photos.” For GPS, ask
“Stage 46.2044, 6.1432 on these two files and switch to Map so I can review.”
Inspect the pending changes in the app and press **Save Changes** to write them.

The desktop bridge listens on IPv4 loopback with a new credential each time
you enable it. Local processes running as your account can use the bridge
while enabled. The stdio adapter returns the requested paths and metadata to
your chosen MCP client. Turning access off disconnects the bridge. When
multiple app instances enable access, the most recently enabled instance is
the one clients discover.
