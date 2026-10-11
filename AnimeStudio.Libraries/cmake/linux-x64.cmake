set(CMAKE_SYSTEM_NAME Linux)
set(CMAKE_SYSTEM_PROCESSOR x86_64)

# Always Zig, even on Linux: one compiler everywhere (the ACL headers need clang's MSVC-style
# delayed template parsing) and glibc 2.27 as the floor, so the libraries load on every distro .NET 10 supports.
if(CMAKE_HOST_WIN32)
    set(ext .cmd)
else()
    set(ext .sh)
endif()
set(CMAKE_C_COMPILER ${CMAKE_CURRENT_LIST_DIR}/zig-cc${ext})
set(CMAKE_CXX_COMPILER ${CMAKE_CURRENT_LIST_DIR}/zig-c++${ext})
set(CMAKE_AR ${CMAKE_CURRENT_LIST_DIR}/zig-ar${ext} CACHE FILEPATH "")
set(CMAKE_RANLIB ${CMAKE_CURRENT_LIST_DIR}/zig-ranlib${ext} CACHE FILEPATH "")

set(CMAKE_FIND_ROOT_PATH_MODE_PROGRAM NEVER)
set(CMAKE_FIND_ROOT_PATH_MODE_LIBRARY ONLY)
set(CMAKE_FIND_ROOT_PATH_MODE_INCLUDE ONLY)
