#!/bin/zsh
set -eu
cd "$(dirname "$0")"
bundle="$PWD/Repla Offline.app"
src="$bundle/Contents/Resources/Source"
root="$HOME/Library/Application Support/Repla Offline"
mkdir -p "$root" "$HOME/Applications"
cd "$root"
if [[ -x env/bin/python && -f models/ru_en/model/model.bin && -f models/en_ru/model/model.bin ]] && env/bin/python -c 'import AppKit, ApplicationServices, ctranslate2, sentencepiece, numpy, certifi'; then
 echo 'Использую установленные компоненты Repla.'
else
echo '1/4  Установка локального окружения Repla'
case "$(uname -m)" in
arm64)
  pkg=d7/ca/bf37d86af6e16e45fa2b1a03300784ff3297aa9252a23dfbeaf6e391e72e/uv-0.8.22-py3-none-macosx_11_0_arm64.whl
  sha=6706b782ad75662df794e186d16b9ffa4946d57c88f21d0eadfd43425794d1b0 ;;
x86_64)
  pkg=28/e9/813f7eb9fb9694c4024362782c8933e37887b5195e189f80dc40f2da5958/uv-0.8.22-py3-none-macosx_10_12_x86_64.whl
  sha=89944e99b04cc8542cb5931306f1c593f00c9d6f2b652fffc4d84d12b915f911 ;;
*) echo 'Нужен Intel или Apple Silicon'; exit 1 ;;
esac
curl -fLSs --retry 3 "https://files.pythonhosted.org/packages/$pkg" -o uv.whl
echo "$sha  uv.whl" | shasum -a 256 -c -
unzip -p uv.whl '*/scripts/uv' > uv
chmod 755 uv
export UV_PYTHON_INSTALL_DIR="$root/python"
if [[ ! -x env/bin/python ]]; then
 ./uv venv --managed-python --python 3.11 env
fi
./uv pip install --python env/bin/python --only-binary :all: 'numpy==1.26.4' 'setuptools==75.8.0' 'PyYAML==6.0.2' 'sentencepiece==0.2.1' 'ctranslate2==4.6.0' 'pyobjc-framework-Cocoa==11.1' 'pyobjc-framework-ApplicationServices==11.1' certifi
fi
mkdir -p Source
cp "$src"/*.py "$src/links.json" Source/
echo '2/4  Установка русской и английской моделей'
env/bin/python -u Source/setup_models.py
echo '3/4  Проверка моделей и интерфейса'
"$bundle/Contents/MacOS/Repla" --check
echo '4/4  Установка приложения'
dest="$HOME/Applications/Repla Offline.app"
if [[ -e "$dest" ]]; then dest="$HOME/Applications/Repla Offline 2.2.3 $(date +%Y%m%d-%H%M%S).app"; fi
/usr/bin/ditto "$bundle" "$dest"
echo "Готово. $dest"
/usr/bin/open -R "$dest"
/usr/bin/open "$dest"
