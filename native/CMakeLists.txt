cmake_minimum_required(VERSION 3.22)
project(QueensMapNative LANGUAGES CXX RC)
if(NOT MSVC OR NOT CMAKE_SIZEOF_VOID_P EQUAL 8 OR NOT CMAKE_BUILD_TYPE STREQUAL "Release")
    message(FATAL_ERROR "Use a Release build with MSVC x64 and Ninja")
endif()
set(UE4SS_SOURCE "" CACHE PATH "RE-UE4SS fc089fb5 source root")
set(UE4SS_DLL "" CACHE FILEPATH "Game__Shipping__Win64 UE4SS.dll")
set(headers "${UE4SS_SOURCE}/UE4SS/include")
file(SHA256 "${UE4SS_DLL}" dll_hash)
file(SHA256 "${headers}/Mod/CppUserModBase.hpp" api_hash)
if(NOT dll_hash STREQUAL "88c51d32f4cd1901fc40c9f54d61cb6fd52f6d4630a43928a901b8a35adb4247"
   OR NOT api_hash STREQUAL "4cbe2b539989b2ef8b006b413d6cdc833ab127bab9441006cdd30a9e0bb8c4ec")
    message(FATAL_ERROR "UE4SS ABI mismatch. QueensMapNative requires fc089fb5.")
endif()

# The release has no .lib. Use only the exports of the matching loader.
find_program(DUMPBIN dumpbin REQUIRED)
execute_process(COMMAND "${DUMPBIN}" /nologo /exports "${UE4SS_DLL}"
                OUTPUT_VARIABLE exports COMMAND_ERROR_IS_FATAL ANY)
string(REGEX MATCHALL "[?][^ \t\r\n]+" names "${exports}")
list(JOIN names "\n" symbols)
file(WRITE "${CMAKE_CURRENT_BINARY_DIR}/UE4SS.def" "LIBRARY UE4SS.dll\nEXPORTS\n${symbols}\n")
execute_process(COMMAND "${CMAKE_AR}" /nologo /machine:x64 /def:UE4SS.def /out:UE4SS.lib
                WORKING_DIRECTORY "${CMAKE_CURRENT_BINARY_DIR}" COMMAND_ERROR_IS_FATAL ANY)

# GUITab only needs File/Macros.hpp. Skip its unused debug UI dependency
# (ImGui and private engine headers) without modifying the checkout.
file(READ "${headers}/GUI/GUITab.hpp" tab)
string(REPLACE "#include <GUI/GUI.hpp>" "" tab "${tab}")
file(WRITE "${CMAKE_CURRENT_BINARY_DIR}/GUI/GUITab.hpp" "${tab}")

find_program(DOTNET dotnet REQUIRED)
file(GLOB core_sources CONFIGURE_DEPENDS core/*.cs ../src/*.cs)
add_custom_command(OUTPUT "${CMAKE_CURRENT_BINARY_DIR}/QueensMapCore.dll"
    COMMAND "${DOTNET}" publish "${CMAKE_CURRENT_SOURCE_DIR}/core/QueensMapCore.csproj"
        -c Release --artifacts-path "${CMAKE_CURRENT_BINARY_DIR}/artifacts"
        -o "${CMAKE_CURRENT_BINARY_DIR}/publish"
    COMMAND "${CMAKE_COMMAND}" -E copy
        "${CMAKE_CURRENT_BINARY_DIR}/publish/QueensMapCore.dll" "${CMAKE_CURRENT_BINARY_DIR}"
    DEPENDS core/QueensMapCore.csproj ${core_sources} VERBATIM)
add_custom_target(MapCore ALL DEPENDS "${CMAKE_CURRENT_BINARY_DIR}/QueensMapCore.dll")
add_library(QueensMapNative SHARED Mod.cpp Input.cpp Progress.cpp Presenter.cpp Worker.cpp Version.rc)
add_dependencies(QueensMapNative MapCore)
set_target_properties(QueensMapNative PROPERTIES OUTPUT_NAME main MSVC_RUNTIME_LIBRARY MultiThreadedDLL)
target_compile_features(QueensMapNative PRIVATE cxx_std_20)
target_compile_options(QueensMapNative PRIVATE "$<$<COMPILE_LANGUAGE:CXX>:/utf-8;/W4;/permissive-;/EHsc>")
target_include_directories(QueensMapNative PRIVATE "${CMAKE_CURRENT_BINARY_DIR}")
target_include_directories(QueensMapNative SYSTEM PRIVATE "${headers}")
foreach(dep IN ITEMS File Input String)
    target_include_directories(QueensMapNative PRIVATE "${UE4SS_SOURCE}/deps/first/${dep}/include")
endforeach()
target_link_libraries(QueensMapNative PRIVATE "${CMAKE_CURRENT_BINARY_DIR}/UE4SS.lib" version comctl32 user32 ole32 windowscodecs)
