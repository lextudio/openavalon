#!/bin/bash
# The two steps of OpenAvalon.Deb.targets: "assemble" adds the command, the menu entry and the icon, "pack" writes the package.
# It needs only bash, tar and gzip, so it also runs on macOS. The values come in the environment.
set -euo pipefail

# The largest PNG picture of the .ico file $1 becomes the file $2; fails if there is none (small icons hold bitmaps only).
png_of_ico() {
  local -a b
  local count i size offset best=0 at=0
  b=($(od -An -v -tu1 -N 6 "$1"))
  count=$((b[4] + b[5] * 256))
  for ((i = 0; i < count; i++)); do
    b=($(od -An -v -tu1 -j $((6 + i * 16)) -N 16 "$1"))
    size=$((b[8] + b[9] * 256 + b[10] * 65536 + b[11] * 16777216))
    offset=$((b[12] + b[13] * 256 + b[14] * 65536 + b[15] * 16777216))
    if ((size > best)) && [[ "$(od -An -v -tx1 -j "${offset}" -N 4 "$1" | tr -d ' \n')" == 89504e47 ]]; then
      best="${size}" at="${offset}"
    fi
  done
  ((best > 0)) || return 1
  dd if="$1" of="$2" bs=1 skip="${at}" count="${best}" 2>/dev/null
}

assemble() {
  local target="${OA_ROOT}usr/lib/${OA_NAME}/${OA_EXECUTABLE}" icon="${OA_NAME}" folder
  mkdir -p "${OA_ROOT}usr/bin" "${OA_ROOT}usr/share/applications"
  if [[ ! -e "${target}" ]]; then
    echo "The publish output has no program ${OA_EXECUTABLE}: PackageFormat=deb needs UseAppHost." >&2
    exit 1
  fi
  ln -sf "../lib/${OA_NAME}/${OA_EXECUTABLE}" "${OA_ROOT}usr/bin/${OA_NAME}"

  if [[ "${OA_ICON}" == *.[iI][cC][oO] ]]; then
    mkdir -p "${OA_ROOT}usr/share/pixmaps"
    png_of_ico "${OA_ICON}" "${OA_ROOT}usr/share/pixmaps/${OA_NAME}.png" || icon=application-x-executable
  elif [[ -n "${OA_ICON}" ]]; then
    case "${OA_ICON}" in
      *.svg) folder=usr/share/icons/hicolor/scalable/apps ;;
      # Of any size: the desktops look here too.
      *) folder=usr/share/pixmaps ;;
    esac
    mkdir -p "${OA_ROOT}${folder}"
    cp "${OA_ICON}" "${OA_ROOT}${folder}/${OA_NAME}.${OA_ICON##*.}"
  else
    icon=application-x-executable
  fi

  if [[ -n "${OA_DESKTOP}" ]]; then
    cp "${OA_DESKTOP}" "${OA_ROOT}usr/share/applications/${OA_ID}.desktop"
  else
    {
      printf '[Desktop Entry]\nType=Application\nName=%s\nExec=/usr/bin/%s\nIcon=%s\n' "${OA_TITLE//\\/\\\\}" "${OA_NAME}" "${icon}"
      # The window's name on Wayland and X11, so that the desktop shows this entry's icon for it.
      printf 'Terminal=false\nCategories=%s\nStartupWMClass=%s\n' "${OA_CATEGORIES}" "${OA_EXECUTABLE}"
    } > "${OA_ROOT}usr/share/applications/${OA_ID}.desktop"
  fi
}

# One member of the ar archive that a Debian package is.
member() {
  local size
  size=$(($(wc -c < "$2")))
  printf '%-16s%-12s%-6s%-6s%-8s%-10s`\n' "$1" "$(date +%s)" 0 0 100644 "${size}"
  cat "$2"
  if ((size % 2)); then printf '\n'; fi
}

archive() {
  local owner=(--owner=0 --group=0 --numeric-owner)
  # The tar of macOS has other names for the same, and would add its extended attributes.
  if tar --version | grep -q bsdtar; then
    owner=(--uid 0 --gid 0 --uname root --gname root --no-xattrs --no-mac-metadata)
  fi
  COPYFILE_DISABLE=1 tar --format=ustar "${owner[@]}" -cf - -C "$1" . | gzip -9n > "$2"
}

pack() {
  local work="${OA_ROOT%/}.work" line size
  rm -rf "${work:?}"
  mkdir -p "${work}/control" "$(dirname "${OA_OUTPUT}")"
  chmod -R u+rwX,go+rX,go-w "${OA_ROOT}"

  size="$(du -sk "${OA_ROOT}" | cut -f1)"
  {
    printf 'Package: %s\nVersion: %s\nArchitecture: %s\nMaintainer: %s\nInstalled-Size: %s\nSection: %s\nPriority: optional\n' \
      "${OA_NAME}" "${OA_VERSION}" "${OA_ARCHITECTURE}" "${OA_MAINTAINER}" "${size}" "${OA_SECTION}"
    if [[ -n "${OA_DEPENDS}" ]]; then printf 'Depends: %s\n' "${OA_DEPENDS}"; fi
    if [[ -n "${OA_HOMEPAGE}" ]]; then printf 'Homepage: %s\n' "${OA_HOMEPAGE}"; fi
    printf 'Description: %s\n' "${OA_TITLE}"
    if [[ -n "${OA_DESCRIPTION}" ]]; then
      # The long description is indented; an empty line is a dot.
      while IFS= read -r line; do
        line="${line%$'\r'}"
        printf ' %s\n' "${line:-.}"
      done <<< "${OA_DESCRIPTION}"
    fi
  } > "${work}/control/control"

  archive "${work}/control" "${work}/control.tar.gz"
  archive "${OA_ROOT}" "${work}/data.tar.gz"
  printf '2.0\n' > "${work}/debian-binary"
  {
    printf '!<arch>\n'
    member debian-binary "${work}/debian-binary"
    member control.tar.gz "${work}/control.tar.gz"
    member data.tar.gz "${work}/data.tar.gz"
  } > "${OA_OUTPUT}"
  rm -rf "${work:?}"
}

"$1"
