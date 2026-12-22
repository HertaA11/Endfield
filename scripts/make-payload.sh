#!/usr/bin/env bash
# 构建 Endfield Android 服务端 payload：ubuntu 24.04 (arm64) + .NET 8 runtime + MongoDB 8 + Campofinale + 资源
set -euo pipefail
ROOT=$(cd "$(dirname "$0")/.." && pwd)
WORK=$ROOT/build-payload
ROOTFS=$WORK/rootfs
JNI_LIBS=$ROOT/app/src/main/jniLibs/arm64-v8a
mkdir -p "$WORK" "$ROOT/app/src/main/assets" "$JNI_LIBS"
rm -f "$JNI_LIBS/libprootloader.so" "$JNI_LIBS/libmongod.so" "$JNI_LIBS/libldlinux.so" \
  "$JNI_LIBS/libguestenv.so" "$JNI_LIBS/libguestdotnet.so"

fail() { echo "::error::$*"; exit 1; }

echo "== enable arm64 binfmt =="
docker run --privileged --rm tonistiigi/binfmt --install arm64 || fail "binfmt 安装失败"

echo "== build arm64 rootfs =="
CID=$(docker run -d --platform linux/arm64 ubuntu:24.04 sleep 3600) || fail "启动 arm64 容器失败"
docker exec "$CID" bash -c "export DEBIAN_FRONTEND=noninteractive; apt-get update -qq; apt-get install -y -qq --no-install-recommends libcurl4t64 libssl3t64 ca-certificates libicu74 zlib1g; apt-get clean; rm -rf /var/lib/apt/lists/*" || {
  echo "::error::容器内 apt 安装失败"
  docker rm -f "$CID" >/dev/null 2>&1 || true
  exit 1
}
docker export "$CID" -o "$WORK/rootfs.tar" || fail "docker export 失败"
docker rm -f "$CID" >/dev/null 2>&1 || true
mkdir -p "$ROOTFS"
tar -xf "$WORK/rootfs.tar" -C "$ROOTFS"

echo "== .NET 8 runtime arm64 =="
curl -L --retry 3 -o "$WORK/dotnet.tgz" \
  https://builds.dotnet.microsoft.com/dotnet/Runtime/8.0.21/dotnet-runtime-8.0.21-linux-arm64.tar.gz || fail "下载 dotnet runtime 失败"
mkdir -p "$ROOTFS/opt/dotnet"
tar -xzf "$WORK/dotnet.tgz" -C "$ROOTFS/opt/dotnet"
test -x "$ROOTFS/opt/dotnet/dotnet" || fail "dotnet runtime 解压异常"

echo "== MongoDB 8.0.17 arm64 =="
curl -L --retry 3 -o "$WORK/mongo.tgz" \
  https://fastdl.mongodb.org/linux/mongodb-linux-aarch64-ubuntu2204-8.0.17.tgz || fail "下载 MongoDB 失败"
mkdir -p "$ROOTFS/opt/mongodb"
tar -xzf "$WORK/mongo.tgz" -C "$ROOTFS/opt/mongodb" --strip-components=1
test -x "$ROOTFS/opt/mongodb/bin/mongod" || fail "MongoDB 解压异常"

echo "== server publish output =="
test -f "$WORK/server-pub/Campofinale.dll" || fail "缺少 build-payload/server-pub（先 dotnet publish）"
mkdir -p "$ROOTFS/opt/endfield/server"
cp -a "$WORK/server-pub/." "$ROOTFS/opt/endfield/server/"

echo "== resources / run / config =="
mkdir -p "$ROOTFS/opt/endfield/exports" "$ROOTFS/opt/endfield/run/logs" "$ROOTFS/opt/endfield/run/mongodb-data"
cp -a "$ROOT/exports/server-resources" "$ROOTFS/opt/endfield/exports/"
cp -a "$ROOT/run/Data" "$ROOTFS/opt/endfield/run/"
cp "$ROOT/run/server_config.json" "$ROOTFS/opt/endfield/run/"

echo "== package Android-executable guest programs =="
cp "$ROOT/payload/loader" "$JNI_LIBS/libprootloader.so"
cp "$ROOTFS/opt/mongodb/bin/mongod" "$JNI_LIBS/libmongod.so"
cp -L "$ROOTFS/lib/ld-linux-aarch64.so.1" "$JNI_LIBS/libldlinux.so"
cp "$ROOTFS/usr/bin/env" "$JNI_LIBS/libguestenv.so"
cp "$ROOTFS/opt/dotnet/dotnet" "$JNI_LIBS/libguestdotnet.so"
chmod 755 "$JNI_LIBS/libprootloader.so" "$JNI_LIBS/libmongod.so" "$JNI_LIBS/libldlinux.so" \
  "$JNI_LIBS/libguestenv.so" "$JNI_LIBS/libguestdotnet.so"
rm "$ROOTFS/opt/mongodb/bin/mongod" "$ROOTFS/opt/dotnet/dotnet"

printf 'nameserver 1.1.1.1\nnameserver 8.8.8.8\n' > "$ROOTFS/etc/resolv.conf"

echo "== payload =="
PAYLOAD=$WORK/payload
mkdir -p "$PAYLOAD"
cp "$ROOT/payload/proot" "$PAYLOAD/proot"
cp "$ROOT/payload/libtalloc.so.2" "$PAYLOAD/libtalloc.so.2"
cp "$ROOT/payload/libandroid-shmem.so" "$PAYLOAD/libandroid-shmem.so"
cp "$ROOT/payload/loader" "$PAYLOAD/loader"
cp "$ROOT/payload/loader32" "$PAYLOAD/loader32"
chmod 755 "$PAYLOAD/loader" "$PAYLOAD/loader32" "$PAYLOAD/proot"
cp -a "$ROOTFS" "$PAYLOAD/rootfs"
tar -czf "$ROOT/app/src/main/assets/payload.bin" -C "$PAYLOAD" .
ls -lh "$ROOT/app/src/main/assets/payload.bin"
