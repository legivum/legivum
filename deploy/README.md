# Your Legivum

This folder is one Legivum. Keep it: the generated database password is in
`secrets/`, the settings are in `.env`, and backups go to `backups/`. The books
and cover photos are in Docker volumes.

| Command | What it does |
| --- | --- |
| `./legivum setup` | changes how Legivum is opened, and starts it |
| `./legivum update` | backs up, then moves to the newest version |
| `./legivum backup` | saves the books and covers to `backups/` |
| `./legivum restore NAME` | puts a backup back |
| `./legivum status`, `logs` | shows what is running, and its messages |
| `./legivum reset-link NAME` | a link for choosing a new password |

Copy `backups/` to another device now and then. A backup on the same disk does
not survive that disk.

The guide: <https://github.com/legivum/legivum/blob/main/docs/install.md>
