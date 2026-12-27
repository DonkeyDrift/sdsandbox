#!/usr/bin/env bash
# 编译 macOS App Nap 原生插件(universal arm64+x86_64)并独立构建带保帧补丁的 app。
# 用法:
#   ./tools/build_macos_background.sh [--output build/donkey_sim_background.app]
#   ./tools/build_macos_background.sh --plugin-only   # 只编 dylib 到 Assets/Plugins,不跑 Unity
# 默认输出 build/donkey_sim_background.app,Unity 日志 build/unity-background-build.log;
# 硬拒绝输出名为 donkey_sim.app,防止覆盖正在运行的验收实例。Unity 版本取 ProjectVersion.txt,
# 可用 UNITY_BIN 环境变量指定 Unity 可执行文件。
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"

PLUGIN_ONLY=0
APP_ARG="build/donkey_sim_background.app"
while [[ $# -gt 0 ]]; do
    case "$1" in
        --plugin-only)
            PLUGIN_ONLY=1
            shift
            ;;
        --output)
            [[ $# -ge 2 ]] || { echo "ERROR: --output 缺少路径" >&2; exit 2; }
            APP_ARG="$2"
            shift 2
            ;;
        -h|--help)
            sed -n '2,9p' "$0"
            exit 0
            ;;
        *)
            APP_ARG="$1"
            shift
            ;;
    esac
done

SRC_MM="$ROOT/tools/mac_background_keeper/MacBackgroundKeeper.mm"
DYLIB_PATH="$ROOT/sdsim/Assets/Plugins/libMacBackgroundKeeper.dylib"
DYLIB_META="$DYLIB_PATH.meta"

mkdir -p "$(dirname "$DYLIB_PATH")"

echo "[MacBackgroundKeeper] Compiling universal dylib (arm64+x86_64)..."
xcrun clang++ -std=c++17 -fobjc-arc -fvisibility=hidden -dynamiclib -O2 \
    -arch arm64 -arch x86_64 -mmacosx-version-min=11.0 \
    "$SRC_MM" \
    -framework Foundation \
    -install_name @rpath/libMacBackgroundKeeper.dylib \
    -o "$DYLIB_PATH"

check_universal() {
    local f="$1"
    local archs
    archs="$(lipo -archs "$f" 2>/dev/null || true)"
    if [[ " $archs " != *" arm64 "* || " $archs " != *" x86_64 "* ]]; then
        echo "ERROR: $f 非 arm64+x86_64 双架构(archs='$archs')" >&2
        exit 1
    fi
}

check_universal "$DYLIB_PATH"

if [[ ! -f "$DYLIB_META" ]]; then
    cat > "$DYLIB_META" <<'EOF'
fileFormatVersion: 2
guid: efed72befa844a5a946b75931ab52dd5
PluginImporter:
  externalObjects: {}
  serializedVersion: 2
  iconMap: {}
  executionOrder: {}
  defineConstraints: []
  isPreloaded: 0
  isOverridable: 0
  isExplicitlyReferenced: 0
  validateReferences: 1
  platformData:
  - first:
      Any: 
    second:
      enabled: 0
      settings: {}
  - first:
      Editor: Editor
    second:
      enabled: 0
      settings:
        DefaultValueInitialized: true
  - first:
      Standalone: OSXUniversal
    second:
      enabled: 1
      settings:
        CPU: AnyCPU
  userData: 
  assetBundleName: 
  assetBundleVariant: 
EOF
fi

echo "[MacBackgroundKeeper] Plugin dylib ready: $DYLIB_PATH ($(lipo -archs "$DYLIB_PATH"))"

if [[ "$PLUGIN_ONLY" -eq 1 ]]; then
    exit 0
fi

case "$APP_ARG" in
    /*) APP_PATH="$APP_ARG" ;;
    *)  APP_PATH="$ROOT/$APP_ARG" ;;
esac

if [[ "$(basename "$APP_PATH")" == "donkey_sim.app" ]]; then
    echo "ERROR: 拒绝覆盖 donkey_sim.app(会冲击正在运行的实例);默认请用 build/donkey_sim_background.app" >&2
    exit 2
fi

LOG_FILE="${LOG_FILE:-$ROOT/build/unity-background-build.log}"
mkdir -p "$(dirname "$APP_PATH")" "$(dirname "$LOG_FILE")"

PROJECT_VERSION_FILE="$ROOT/sdsim/ProjectSettings/ProjectVersion.txt"
UNITY_VERSION="$(sed -n 's/^m_EditorVersion:[[:space:]]*//p' "$PROJECT_VERSION_FILE" | tr -d '[:space:]')"
UNITY_BIN="${UNITY_BIN:-/Applications/Unity/Hub/Editor/${UNITY_VERSION}/Unity.app/Contents/MacOS/Unity}"

if [[ ! -x "$UNITY_BIN" ]]; then
    echo "ERROR: Unity 不可执行: $UNITY_BIN(与 ProjectVersion.txt 版本 ${UNITY_VERSION} 不符;可用 UNITY_BIN 覆盖)" >&2
    exit 1
fi

echo "[MacBackgroundKeeper] Running Unity $UNITY_VERSION batchmode build -> $APP_PATH"
echo "[MacBackgroundKeeper] Unity log: $LOG_FILE"
set +e
"$UNITY_BIN" -batchmode -projectPath "$ROOT/sdsim" -quit \
    -executeMethod BuildCommand.Build \
    -buildTarget StandaloneOSX \
    -buildTargetStandaloneOSX "$APP_PATH" \
    -logFile "$LOG_FILE"
UNITY_RC=$?
set -e

if [[ "$UNITY_RC" -ne 0 ]]; then
    echo "ERROR: Unity 退出码 $UNITY_RC,详见 $LOG_FILE" >&2
    exit "$UNITY_RC"
fi
if grep -E "error CS|result=Failed|BuildResult.*Failed" "$LOG_FILE" >/dev/null; then
    echo "ERROR: Unity 日志含编译/构建失败,详见 $LOG_FILE" >&2
    grep -E "error CS|result=Failed|BuildResult.*Failed" "$LOG_FILE" | head -20 >&2
    exit 1
fi

if [[ ! -x "$APP_PATH/Contents/MacOS/donkey_sim" ]]; then
    echo "ERROR: 构建产物可执行文件不存在: $APP_PATH/Contents/MacOS/donkey_sim" >&2
    exit 1
fi

EMBEDDED_DYLIB="$(find "$APP_PATH/Contents" -name "libMacBackgroundKeeper.dylib" -type f | head -n 1 || true)"
if [[ -z "$EMBEDDED_DYLIB" ]]; then
    echo "ERROR: 构建产物内未找到 libMacBackgroundKeeper.dylib(检查 .meta 导入设置)" >&2
    exit 1
fi
check_universal "$EMBEDDED_DYLIB"

echo "OK: $APP_PATH"
echo "  embedded plugin: $EMBEDDED_DYLIB ($(lipo -archs "$EMBEDDED_DYLIB"))"
echo "  build log: $LOG_FILE"
