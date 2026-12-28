#!/bin/bash
# 本地构建或测试，不安装应用。各测试进程拥有独立的沙盒标识。
set -eu
cd "$(dirname "$0")"
build="${BUILD_DIR:-$PWD/../build/macos}"
flags=(-swift-version 5 -parse-as-library -target "$(uname -m)-apple-macosx14.0" -module-cache-path "$build/cache")

# 复用仓库内的极光雪山，产物仅做本机临时签名。
compile() {
    local name="$1" id="$2" dir="$build/$1.app/Contents"
    shift 2
    mkdir -p "$dir/MacOS" "$dir/Resources"
    cp Info.plist "$dir/Info.plist"
    plutil -replace CFBundleIdentifier -string "local.huajing.$id" "$dir/Info.plist"
    plutil -replace CFBundleName -string "$name" "$dir/Info.plist"
    plutil -replace CFBundleDisplayName -string "$name" "$dir/Info.plist"
    cp ../art/Aurora.png "$dir/Resources/Default.png"
    swiftc "${flags[@]}" "$@" -o "$dir/MacOS/Huajing"
    codesign --force --sign - --entitlements Overlay.entitlements "$build/$name.app"
    codesign --verify --strict "$build/$name.app"
}

case "${1:-app}" in
    app)
        compile 花境 overlay -O Sources/*.swift
        echo "$build/花境.app"
        ;;
    check)
        # 只渲染测试进程自己的模拟面板。
        compile Check viewtest -D QA Sources/*.swift Tests/Check.swift
        "$build/Check.app/Contents/MacOS/Huajing" > "$build/preview.png"
        ;;
    follow)
        # 观察器只能跟随 Host，两个进程均会自动退出。
        compile Host fixture -D QA Tests/Host.swift
        compile Follow trackingtest -D QA Sources/{Tracking,Preferences,Wallpaper}.swift Tests/Follow.swift
        "$build/Follow.app/Contents/MacOS/Huajing" &
        observer=$!
        sleep 1
        open -n "$build/Host.app"
        wait "$observer"
        ;;
    *) echo "用法: $0 [app|check|follow]" >&2; exit 2 ;;
esac
