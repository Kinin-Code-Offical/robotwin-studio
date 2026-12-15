#!/bin/bash
# Waits for the ros container's rosbridge on port 9090: wait_bridge.sh MINUTES
# A slow package mirror used to run the wait out; the step ended green and the test then found nothing to connect to.
minutes=${1:-20}
for _ in $(seq 1 $((minutes * 30))); do
  if (echo > /dev/tcp/127.0.0.1/9090) 2>/dev/null; then
    echo "rosbridge is up after ${SECONDS} s"
    docker logs ros 2>&1 | tail -5
    exit 0
  fi
  if [ "$(docker inspect -f '{{.State.Running}}' ros 2>/dev/null)" != "true" ]; then
    echo "::error::The ROS container ended before its rosbridge came up"
    docker logs ros 2>&1 | tail -60
    exit 1
  fi
  sleep 2
done
echo "::error::No rosbridge on port 9090 after ${minutes} minutes"
docker top ros
docker logs ros 2>&1 | tail -60
exit 1
