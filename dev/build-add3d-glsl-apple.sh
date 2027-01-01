#!/bin/bash
# Builds drawnui_add3d_glsl.xcframework (the 3D add-on's GL ES to Metal MSL translator, crate drawnui-add3d-glsl of
# DrawnUi.Rust, as a static library) for iOS arm64, the iOS simulator on arm64, Mac Catalyst arm64 + x86_64 and
# macOS arm64 + x86_64, from the DrawnUi.Rust commit given, into src/Maui/Addons/DrawnUi.Maui.Add3d/Apple/Native,
# and records that commit in SOURCE.txt there. Runs on a Mac.
#
#   dev/build-add3d-glsl-apple.sh /path/to/DrawnUi.Rust <sha>
#
# Needs: Rust (rustup) and Xcode command line tools.
set -euo pipefail
rust="$1"
commit="$2"
repo="$(cd "$(dirname "$0")/.." && pwd)"
native="$repo/src/Maui/Addons/DrawnUi.Maui.Add3d/Apple/Native"
targets="aarch64-apple-ios aarch64-apple-ios-sim aarch64-apple-ios-macabi x86_64-apple-ios-macabi aarch64-apple-darwin x86_64-apple-darwin"
rustup target add $targets

# A worktree at the pinned commit: the build never depends on what the checkout has open. It sits beside the
# DrawnUi.Rust checkout: its Cargo.toml patches crates to sibling checkouts (../rust-skia, ../android-activity).
work="$(cd "$rust/.." && pwd)/drawnui-add3d-glsl-$commit"
[ -d "$work" ] || git -C "$rust" worktree add --detach "$work" "$commit"
trap 'git -C "$rust" worktree remove --force "$work"' EXIT
# Its own target folder: a target-dir shared in ~/.cargo/config.toml would put the libraries elsewhere.
export CARGO_TARGET_DIR="$work/target"
export CARGO_PROFILE_RELEASE_LTO=fat CARGO_PROFILE_RELEASE_CODEGEN_UNITS=1 CARGO_PROFILE_RELEASE_PANIC=unwind
# No folder of this Mac in the library (from 0ffc0609 on).
[ -f "$work/dev/remap-paths.sh" ] && source "$work/dev/remap-paths.sh"
for t in $targets; do
    (cd "$work" && cargo rustc -p drawnui-add3d-glsl --release --target "$t" --crate-type staticlib)
done
lib() { echo "$work/target/$1/release/libdrawnui_add3d_glsl.a"; }

# Debug info out: the app's linker keeps only what it calls.
out="$work/target/glsl-apple"
rm -rf "$out" && mkdir -p "$out/ios" "$out/sim" "$out/catalyst" "$out/macos"
strip -S -x -o "$out/ios/libdrawnui_add3d_glsl.a" "$(lib aarch64-apple-ios)"
strip -S -x -o "$out/sim/libdrawnui_add3d_glsl.a" "$(lib aarch64-apple-ios-sim)"
lipo -create "$(lib aarch64-apple-ios-macabi)" "$(lib x86_64-apple-ios-macabi)" -output "$out/catalyst/fat.a"
strip -S -x -o "$out/catalyst/libdrawnui_add3d_glsl.a" "$out/catalyst/fat.a"
rm "$out/catalyst/fat.a"
lipo -create "$(lib aarch64-apple-darwin)" "$(lib x86_64-apple-darwin)" -output "$out/macos/fat.a"
strip -S -x -o "$out/macos/libdrawnui_add3d_glsl.a" "$out/macos/fat.a"
rm "$out/macos/fat.a"

rm -rf "$native/drawnui_add3d_glsl.xcframework"
mkdir -p "$native"
xcodebuild -create-xcframework \
    -library "$out/ios/libdrawnui_add3d_glsl.a" \
    -library "$out/sim/libdrawnui_add3d_glsl.a" \
    -library "$out/catalyst/libdrawnui_add3d_glsl.a" \
    -library "$out/macos/libdrawnui_add3d_glsl.a" \
    -output "$native/drawnui_add3d_glsl.xcframework"
for d in ios sim catalyst macos; do
    printf '%s: %s bytes\n' "$d" "$(stat -f %z "$out/$d/libdrawnui_add3d_glsl.a")"
done

cat > "$native/SOURCE.txt" <<EOF
drawnui_add3d_glsl.xcframework: the 3D add-on's GL ES to Metal MSL translator (crate drawnui-add3d-glsl of
DrawnUi.Rust, the same vk_glsl text pass and naga that DrawnUI for Rust uses), built by dev/build-add3d-glsl-apple.sh.
repository: https://github.com/DrawnUi/DrawnUi.Rust
commit: $commit
profile: release, fat LTO, one codegen unit, static library, debug symbols stripped
slices: ios-arm64, ios-arm64-simulator, ios-arm64_x86_64-maccatalyst, macos-arm64_x86_64
EOF
