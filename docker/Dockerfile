FROM debian:bookworm-slim AS base
RUN rm -f /etc/apt/apt.conf.d/docker-clean && echo 'Acquire::Retries "5";' > /etc/apt/apt.conf.d/80-retries
RUN --mount=type=cache,target=/var/cache/apt apt-get update && apt-get install -y --no-install-recommends \
    libopencv-imgcodecs406 libopencv-imgproc406 libcpp-httplib0.11 curl ca-certificates && rm -rf /var/lib/apt/lists/*
WORKDIR /opt/lab

FROM base AS build
RUN --mount=type=cache,target=/var/cache/apt apt-get update && apt-get install -y --no-install-recommends \
    g++ cmake make libopencv-imgcodecs-dev libopencv-imgproc-dev libcpp-httplib-dev pkg-config
COPY deps/ort/ /opt/lab/deps/ort/
COPY deps/json.hpp /opt/lab/deps/
COPY src/ /opt/lab/src/
RUN cmake -S src/Server -B build -DCMAKE_BUILD_TYPE=Release && cmake --build build -j2

FROM base
COPY --from=build /opt/lab/build/vision-server /opt/lab/
COPY deps/ort/lib/libonnxruntime.so /opt/lab/libonnxruntime.so.1
ENV LD_LIBRARY_PATH=/opt/lab
USER 65534
ENTRYPOINT ["/opt/lab/vision-server"]
