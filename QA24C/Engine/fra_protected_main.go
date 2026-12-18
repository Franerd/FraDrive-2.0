package main
import (
 _ "github.com/rclone/rclone/backend/alias"
 _ "github.com/rclone/rclone/backend/onedrive"
 _ "github.com/rclone/rclone/backend/drive"
 _ "github.com/rclone/rclone/backend/local"
 "github.com/rclone/rclone/cmd"
 _ "github.com/rclone/rclone/cmd/cmount"
 _ "github.com/rclone/rclone/cmd/rcd"
)
func main(){cmd.Main()}