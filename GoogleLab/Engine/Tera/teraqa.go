// Sync files and directories to and from local and remote object stores
//
// Nick Craig-Wood <nick@craig-wood.com>
package main

import (
_ "github.com/rclone/rclone/cmd/cat"
_ "github.com/rclone/rclone/cmd/lsjson"
_ "github.com/rclone/rclone/cmd/mkdir"
_ "github.com/rclone/rclone/cmd/rmdir"
_ "github.com/rclone/rclone/cmd/deletefile"
_ "github.com/rclone/rclone/cmd/copyto"

	_ "github.com/rclone/rclone/backend/terabox" // import all backends
	_ "github.com/rclone/rclone/backend/local" // import plugins
	"github.com/rclone/rclone/cmd"
	_ "github.com/rclone/rclone/cmd/cmount" // import all commands
)

func main() {
	cmd.Main()
}
