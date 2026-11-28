cmake_minimum_required(VERSION 3.22)
project(connector C)

# libzt.so 由 .runtime/libzt 用 NDK 编译产出，按 ABI 放在
#   app/src/main/jniLibs/<abi>/libzt.so
# 头文件在 app/src/main/cpp/include/ZeroTierSockets.h
set(JNI_LIBS "${CMAKE_CURRENT_SOURCE_DIR}/../jniLibs")

add_library(zt SHARED IMPORTED)
set_target_properties(zt PROPERTIES
        IMPORTED_LOCATION "${JNI_LIBS}/${CMAKE_ANDROID_ARCH_ABI}/libzt.so")

add_library(connector SHARED connector.c)

target_include_directories(connector PRIVATE "${CMAKE_CURRENT_SOURCE_DIR}/include")

target_link_libraries(connector zt log)
