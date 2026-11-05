# Included by the <rid>.cmake files, which set CMAKE_SYSTEM_NAME, CMAKE_SYSTEM_PROCESSOR and AS_ZIG_TARGET first.

# Zig on Linux too: the ACL headers need clang's delayed template parsing, and glibc 2.27 is the oldest one .NET 10
# supports.
if(CMAKE_HOST_WIN32)
    set(ext .cmd)
else()
    set(ext .sh)
endif()
set(CMAKE_C_COMPILER ${CMAKE_CURRENT_LIST_DIR}/zig-cc${ext})
set(CMAKE_CXX_COMPILER ${CMAKE_CURRENT_LIST_DIR}/zig-c++${ext})
set(CMAKE_C_COMPILER_TARGET ${AS_ZIG_TARGET})
set(CMAKE_CXX_COMPILER_TARGET ${AS_ZIG_TARGET})
set(CMAKE_ASM_COMPILER_TARGET ${AS_ZIG_TARGET})
set(CMAKE_AR ${CMAKE_CURRENT_LIST_DIR}/zig-ar${ext} CACHE FILEPATH "")
set(CMAKE_RANLIB ${CMAKE_CURRENT_LIST_DIR}/zig-ranlib${ext} CACHE FILEPATH "")

set(CMAKE_FIND_ROOT_PATH_MODE_PROGRAM NEVER)
set(CMAKE_FIND_ROOT_PATH_MODE_LIBRARY ONLY)
set(CMAKE_FIND_ROOT_PATH_MODE_INCLUDE ONLY)
