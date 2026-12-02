# [d8-3] A plain ESP-IDF application (app_main, no Arduino): CI builds it with idf.py in Espressif's image and
# RobotWin's RealIdfTests runs its ELF on the Xtensa emulator.
cmake_minimum_required(VERSION 3.16)
include($ENV{IDF_PATH}/tools/cmake/project.cmake)
project(rw_idf_hello)
