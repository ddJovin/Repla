#!/bin/zsh
set -eu
cd "$HOME/Library/Application Support/Repla Offline"
exec env/bin/python Source/main.py
