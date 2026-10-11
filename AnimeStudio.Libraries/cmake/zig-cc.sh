#!/bin/sh
exec zig cc -target x86_64-linux-gnu.2.27 "$@"
