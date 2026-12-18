cmake_minimum_required(VERSION 3.24)
project(OrionCE LANGUAGES C CXX)
# FIX CMAKE'S OEM DECODING OF UTF-8 /SHOWINCLUDES ON SPANISH MSVC.
if(CMAKE_CL_SHOWINCLUDES_PREFIX MATCHES "^Nota: inclusi.+n del archivo: ")
    set(CMAKE_CL_SHOWINCLUDES_PREFIX "Nota: inclusión del archivo: ")
endif()
set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_RUNTIME_OUTPUT_DIRECTORY "${CMAKE_BINARY_DIR}/bin")
set(ORION_USE_SYSTEM_DEPS ON CACHE BOOL "")
foreach(part COMMON CORE SYNC)
    set(ORION_${part}_BUILD_SHARED OFF CACHE BOOL "")
endforeach()
set(ORION_CORE_BIGOBJ_ENABLED ON CACHE BOOL "")
set(app "${CMAKE_CURRENT_SOURCE_DIR}/external/orion-gtk/app/src")
set(core "${app}/core_module")
set(deps "${CMAKE_CURRENT_SOURCE_DIR}/vcpkg_installed/x64-windows")
set(sdk "${CMAKE_CURRENT_SOURCE_DIR}/../sdk")
function(import_lib name file)
    add_library(${name} UNKNOWN IMPORTED GLOBAL)
    set_target_properties(${name} PROPERTIES IMPORTED_LOCATION "${deps}/lib/${file}.lib"
        INTERFACE_INCLUDE_DIRECTORIES "${deps}/include")
endfunction()
import_lib(CURL::libcurl libcurl_imp)
import_lib(OpenSSL::Crypto crypto)
import_lib(ZLIB::ZLIB zlib)
import_lib(libzip::zip zip)
import_lib(libuv::uv uv)
import_lib(reflectcpp::reflectcpp reflectcpp)
import_lib(unofficial::sqlite3::sqlite3 sqlite3)
set_property(TARGET reflectcpp::reflectcpp PROPERTY INTERFACE_LINK_LIBRARIES "${deps}/lib/yyjson.lib")
set_property(TARGET reflectcpp::reflectcpp PROPERTY INTERFACE_COMPILE_DEFINITIONS YYJSON_IMPORTS)
set_property(TARGET libuv::uv PROPERTY INTERFACE_COMPILE_DEFINITIONS USING_UV_SHARED=1)
add_compile_definitions(ORION_STATIC_COMMON)
add_compile_options(/utf-8 /bigobj /EHsc /Gy)
add_subdirectory("${core}" core)
# OMIT TEST RUNNERS FROM THE RELEASE LIBRARIES.
foreach(lib orion_common orion_sync orion_core orion_net)
    get_target_property(files ${lib} SOURCES)
    list(FILTER files EXCLUDE REGEX "(_test[.]cpp$|^test/|^core/profiles_db/test[.]cpp$)")
    set_property(TARGET ${lib} PROPERTY SOURCES "${files}")
endforeach()
set(src "${CMAKE_CURRENT_SOURCE_DIR}/orionbackend")
add_library(OrionBackend SHARED
    orionbackend/dllmain.cpp orionbackend/common_db.cpp orionbackend/dpapi_password_storage.cpp
    orionbackend/engine_loader.cpp orionbackend/exports.cpp orionbackend/bridge_hosts.cpp
    orionbackend/notification_bridge.cpp orionbackend/utils.cpp)
target_compile_definitions(OrionBackend PRIVATE ORIONBACKEND_EXPORTS)
# KEEP THE BACKEND'S EXCEPTION AND STL SETTINGS SEPARATE FROM THE CORE.
target_link_libraries(OrionBackend PRIVATE "$<LINK_ONLY:orion_core>" "$<LINK_ONLY:orion_common>"
    "$<LINK_ONLY:orion_sync>" "$<LINK_ONLY:orion_net>" "${deps}/lib/pugixml.lib" "${deps}/lib/ssl.lib")
add_library(OrionEngineWK SHARED
    orionbackend/extension_scheme_webkit.cpp orionbackend/host_shim.cpp
    orionbackend/script_bridge_webkit.cpp orionbackend/webkit.cpp orionbackend/webkit_engine_plugin.cpp
    orionbackend/webkit/Common.cpp orionbackend/webkit/Common2.cpp
    orionbackend/webkit/WebKitBrowserWindow.cpp orionbackend/webkit/WebkitCommon.cpp
    "${app}/window/orion_webview_tabview_widgets/scripts/autofill_scripts.cpp")
target_compile_definitions(OrionEngineWK PRIVATE ORION_PUBLIC_WEBKIT)
target_include_directories(OrionEngineWK BEFORE PRIVATE "${sdk}/include")
target_link_libraries(OrionEngineWK PRIVATE "${sdk}/lib/WebKit2.lib")
foreach(target OrionBackend OrionEngineWK)
    add_dependencies(${target} orion_core_codegen)
    target_include_directories(${target} PRIVATE "${src}" "${app}" "${core}/common" "${core}"
        "${CMAKE_BINARY_DIR}/core" "${deps}/include")
    target_compile_definitions(${target} PRIVATE _UNICODE UNICODE _WINDOWS _USRDLL)
    target_compile_options(${target} PRIVATE /permissive- /sdl)
    target_link_libraries(${target} PRIVATE ws2_32 iphlpapi userenv psapi shlwapi comctl32 dbghelp crypt32 normaliz)
    target_link_options(${target} PRIVATE /OPT:REF /OPT:ICF /DYNAMICBASE /NXCOMPAT)
endforeach()
