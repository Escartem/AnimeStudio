cmake_minimum_required(VERSION 3.24)
project(AnimeStudio.Natives C CXX)

# Native libraries for every runtime except win-x64, which uses the vcxproj files. See CMakePresets.json.

set(AS_ROOT ${CMAKE_CURRENT_SOURCE_DIR}/..)
set(AS_OUTPUT_DIR ${CMAKE_CURRENT_SOURCE_DIR}/${AS_RID} CACHE PATH "Where the built libraries go")
set(AS_FBX_SDK "" CACHE PATH "Autodesk FBX SDK root, AnimeStudio.FBXNative is skipped when empty")

set(CMAKE_POSITION_INDEPENDENT_CODE ON)
set(CMAKE_C_VISIBILITY_PRESET hidden)
set(CMAKE_CXX_VISIBILITY_PRESET hidden)
set(CMAKE_VISIBILITY_INLINES_HIDDEN ON)
set(CMAKE_LIBRARY_OUTPUT_DIRECTORY ${AS_OUTPUT_DIR})
add_link_options($<$<CONFIG:Release>:-s>)

set(OOZ_DIR ${AS_ROOT}/AnimeStudio.Ooz)
add_library(AnimeStudio.Ooz SHARED
    ${OOZ_DIR}/bitknit.cpp
    ${OOZ_DIR}/compr_entropy.cpp
    ${OOZ_DIR}/compr_kraken.cpp
    ${OOZ_DIR}/compr_leviathan.cpp
    ${OOZ_DIR}/compr_match_finder.cpp
    ${OOZ_DIR}/compr_mermaid.cpp
    ${OOZ_DIR}/compr_multiarray.cpp
    ${OOZ_DIR}/compr_tans.cpp
    ${OOZ_DIR}/compress.cpp
    ${OOZ_DIR}/kraken.cpp
    ${OOZ_DIR}/lzna.cpp)
target_compile_features(AnimeStudio.Ooz PRIVATE cxx_std_17)
target_compile_definitions(AnimeStudio.Ooz PRIVATE OOZ_DYNAMIC OOZ_BUILD_DLL NDEBUG)
target_include_directories(AnimeStudio.Ooz PRIVATE ${OOZ_DIR} ${OOZ_DIR}/simde)
target_compile_options(AnimeStudio.Ooz PRIVATE -w)

# ACL wrappers, header-only ACL/RTM copies live in each project folder.
function(as_acl name std)
    set(dir ${AS_ROOT}/AnimeStudio.ACL/AnimeStudio.ACL.${name})
    set(sources ${ARGN})
    list(TRANSFORM sources PREPEND ${dir}/)
    add_library(AnimeStudio.ACL.${name} SHARED ${sources})
    target_compile_features(AnimeStudio.ACL.${name} PRIVATE cxx_std_${std})
    target_compile_definitions(AnimeStudio.ACL.${name} PRIVATE NDEBUG _AS_DLL ACL${name}_EXPORTS)
    target_include_directories(AnimeStudio.ACL.${name} PRIVATE ${dir})
    # These ACL versions only build with MSVC's template parsing.
    target_compile_options(AnimeStudio.ACL.${name} PRIVATE -w -fdelayed-template-parsing -Wno-missing-template-arg-list-after-template-kw)
endfunction()

as_acl(DB 14 dllmain.cpp)
as_acl(MHY 14 dllmain.cpp)
as_acl(SR 14 dllmain.cpp)
as_acl(ZZZ 14 dllmain.cpp)
as_acl(ZZZV2 20 ACLLibrary.cpp)
# The Windows build enables AVX2 for SR as well.
target_compile_options(AnimeStudio.ACL.SR PRIVATE -mavx2 -mfma)

add_subdirectory(${AS_ROOT}/AnimeStudio.Audio audio)
set_target_properties(AnimeStudio.Audio PROPERTIES LIBRARY_OUTPUT_DIRECTORY ${AS_OUTPUT_DIR})

# FBX needs Autodesk's SDK for the target platform, which can't be redistributed.
if(AS_FBX_SDK)
    set(FBX_DIR ${AS_ROOT}/AnimeStudio.FBXNative)
    add_library(AnimeStudio.FBXNative SHARED
        ${FBX_DIR}/api.cpp
        ${FBX_DIR}/asfbx_anim_context.cpp
        ${FBX_DIR}/asfbx_context.cpp
        ${FBX_DIR}/asfbx_morph_context.cpp
        ${FBX_DIR}/asfbx_skin_context.cpp
        ${FBX_DIR}/utils.cpp)
    target_compile_features(AnimeStudio.FBXNative PRIVATE cxx_std_17)
    target_compile_definitions(AnimeStudio.FBXNative PRIVATE NDEBUG _AS_DLL)
    target_include_directories(AnimeStudio.FBXNative PRIVATE ${AS_FBX_SDK}/include)
    find_library(FBX_LIB NAMES libfbxsdk.a fbxsdk PATHS ${AS_FBX_SDK}/lib PATH_SUFFIXES release x64/release gcc/x64/release REQUIRED NO_DEFAULT_PATH)
    target_link_libraries(AnimeStudio.FBXNative PRIVATE ${FBX_LIB} xml2 z pthread dl)
else()
    message(STATUS "AS_FBX_SDK not set, skipping AnimeStudio.FBXNative")
endif()
