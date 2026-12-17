#!/bin/zsh
set -eu
cd "$HOME/Library/Application Support/Repla Offline"
echo 'de fr es it pt pl uk tr ko ja zh'
read "lang?Код языка: "
env/bin/python -u Source/setup_models.py "$lang"
echo 'Перезапустите Repla.'
