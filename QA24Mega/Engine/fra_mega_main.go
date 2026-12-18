package main
import (
 _ "github.com/rclone/rclone/backend/mega"
 _ "github.com/rclone/rclone/backend/local"
 "github.com/rclone/rclone/cmd"
 _ "github.com/rclone/rclone/cmd/cmount"
 _ "github.com/rclone/rclone/cmd/rcd"
 _ "github.com/rclone/rclone/cmd/about"
 _ "github.com/rclone/rclone/cmd/obscure"
)
func main(){cmd.Main()}
