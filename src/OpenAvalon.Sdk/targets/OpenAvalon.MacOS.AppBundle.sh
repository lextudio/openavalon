#!/bin/bash
# The two steps of OpenAvalon.MacOS.AppBundle.targets that need Apple's tools: "info" writes Info.plist, "sign" signs the bundle.
# The values come in the environment, so that no title or path needs quoting.
set -euo pipefail

info() {
  local plist="${OA_APP}/Contents/Info.plist" name
  if [[ -n "${OA_INFO_PLIST}" ]]; then
    cp "${OA_INFO_PLIST}" "${plist}"
    chmod u+w "${plist}"
    plutil -convert xml1 "${plist}"
  else
    printf '<?xml version="1.0" encoding="UTF-8"?>\n<plist version="1.0"><dict/></plist>\n' > "${plist}"
  fi

  # The project's own keys win.
  put() {
    plutil -extract "$1" xml1 -o /dev/null "${plist}" > /dev/null 2>&1 || plutil -insert "$1" "$2" "$3" "${plist}"
  }
  put CFBundleExecutable -string "${OA_EXECUTABLE}"
  put CFBundleIdentifier -string "${OA_ID}"
  put CFBundleName -string "${OA_TITLE}"
  put CFBundleDisplayName -string "${OA_TITLE}"
  put CFBundleShortVersionString -string "${OA_SHORT_VERSION}"
  put CFBundleVersion -string "${OA_VERSION}"
  put CFBundlePackageType -string APPL
  put CFBundleInfoDictionaryVersion -string 6.0
  put LSMinimumSystemVersion -string "${OA_MINIMUM_SYSTEM}"
  put NSHighResolutionCapable -bool true
  put NSPrincipalClass -string NSApplication
  if [[ -n "${OA_ICON}" ]]; then
    put CFBundleIconFile -string "${OA_ICON}"
  fi
}

sign() {
  local options=(--force --sign "${OA_CODESIGN_KEY:--}") folder executable
  if [[ -n "${OA_CODESIGN_KEY}" && "${OA_CODESIGN_KEY}" != - ]]; then
    # Notarization asks for both.
    options+=(--options runtime --timestamp)
  fi

  executable="$(plutil -extract CFBundleExecutable raw -o - "${OA_APP}/Contents/Info.plist")"
  # codesign takes everything in these folders for code of its own, also a .json: each file is signed before the bundle.
  # A bundle inside the bundle is signed as a whole, by the project that adds it.
  for folder in MacOS Frameworks Helpers; do
    [[ -d "${OA_APP}/Contents/${folder}" ]] || continue
    find "${OA_APP}/Contents/${folder}" -type f ! -path "${OA_APP}/Contents/MacOS/${executable}" \
      ! -path "${OA_APP}/*.framework/*" ! -path "${OA_APP}/*.app/*" ! -path "${OA_APP}/*.xpc/*" -print0 |
      xargs -0 codesign "${options[@]}"
  done
  codesign "${options[@]}" --entitlements "${OA_ENTITLEMENTS}" "${OA_APP}"
  codesign --verify --deep --strict "${OA_APP}"
}

"$1"
