cmake_minimum_required(VERSION 3.24)
project(AnimeStudio.Audio C)

include(FetchContent)

set(CMAKE_C_STANDARD 11)
set(CMAKE_POSITION_INDEPENDENT_CODE ON)
set(CMAKE_C_VISIBILITY_PRESET hidden)
set(BUILD_SHARED_LIBS OFF CACHE BOOL "" FORCE)
set(BUILD_TESTING OFF CACHE BOOL "" FORCE)
set(INSTALL_DOCS OFF CACHE BOOL "" FORCE)
if(MSVC)
    set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")
endif()

# vorbis 1.3.7 asks for CMake 2.8, which CMake 4 refuses.
set(CMAKE_POLICY_VERSION_MINIMUM 3.5)

FetchContent_Declare(ogg
    GIT_REPOSITORY https://github.com/xiph/ogg.git
    GIT_TAG v1.3.6
    GIT_SHALLOW ON
    OVERRIDE_FIND_PACKAGE)
FetchContent_Declare(vorbis
    GIT_REPOSITORY https://github.com/xiph/vorbis.git
    GIT_TAG v1.3.7
    GIT_SHALLOW ON)
set(BUILD_PROGRAMS OFF CACHE BOOL "" FORCE)
set(BUILD_LIBOUT123 OFF CACHE BOOL "" FORCE)
set(NETWORK OFF CACHE BOOL "" FORCE)
# mpg123 detects NEON with POSIX signals, Windows has none. Setting the result here gives the generic C decoder.
if(WIN32 AND CMAKE_SYSTEM_PROCESSOR MATCHES "ARM64|aarch64")
    set(HAVE_ARCH_IS_ARM64 OFF CACHE INTERNAL "" FORCE)
    set(ARCH_IS_ARM64 OFF CACHE INTERNAL "" FORCE)
endif()
FetchContent_Declare(mpg123
    URL https://www.mpg123.de/download/mpg123-1.32.10.tar.bz2
    URL_HASH SHA256=87b2c17fe0c979d3ef38eeceff6362b35b28ac8589fbf1854b5be75c9ab6557c
    SOURCE_SUBDIR ports/cmake)
FetchContent_MakeAvailable(ogg vorbis mpg123)

set(VGM_DIR ${CMAKE_CURRENT_SOURCE_DIR}/vgmstream)
file(GLOB VGM_SOURCES
    ${VGM_DIR}/src/*.c
    ${VGM_DIR}/src/base/*.c
    ${VGM_DIR}/src/coding/*.c
    ${VGM_DIR}/src/coding/libs/*.c
    ${VGM_DIR}/src/layout/*.c
    ${VGM_DIR}/src/meta/*.c
    ${VGM_DIR}/src/util/*.c)

add_library(AnimeStudio.Audio SHARED
    ${VGM_SOURCES}
    src/as_audio.c
    src/miniaudio_impl.c)

# MSVC only, the Zig builds have no resource compiler.
if(MSVC)
    target_sources(AnimeStudio.Audio PRIVATE src/AnimeStudio.Audio.rc)
endif()

# mpg123's own header, vgmstream has an older copy in ext_includes.
target_include_directories(AnimeStudio.Audio PRIVATE
    ${mpg123_SOURCE_DIR}/src/include
    ${VGM_DIR}
    ${VGM_DIR}/src
    ${VGM_DIR}/ext_includes
    ${CMAKE_CURRENT_SOURCE_DIR}/miniaudio)

target_compile_definitions(AnimeStudio.Audio PRIVATE VGM_USE_VORBIS VGM_USE_MPEG AS_AUDIO_EXPORT)
target_link_libraries(AnimeStudio.Audio PRIVATE vorbisfile vorbis ogg libmpg123)

if(MSVC)
    target_compile_definitions(AnimeStudio.Audio PRIVATE _CRT_SECURE_NO_WARNINGS _CRT_NONSTDC_NO_DEPRECATE)
    target_compile_options(AnimeStudio.Audio PRIVATE /W1 /wd4244 /wd4267 /wd4996)
else()
    target_link_libraries(AnimeStudio.Audio PRIVATE m)
    target_compile_options(AnimeStudio.Audio PRIVATE -w)
endif()

if(APPLE)
    target_link_libraries(AnimeStudio.Audio PRIVATE "-framework CoreFoundation" "-framework CoreAudio" "-framework AudioToolbox")
elseif(UNIX)
    target_link_libraries(AnimeStudio.Audio PRIVATE pthread dl)
endif()
