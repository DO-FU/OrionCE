#pragma once

#include <string>

class BrowserEngine;

// LOAD THE WEBKIT PLUGIN ONCE AND RELEASE IT IF ABI VALIDATION FAILS.
BrowserEngine* orionLoadEngine(const char* name, std::string& error);

// The loaded engine, or nullptr before orionLoadEngine succeeds.
BrowserEngine* orionLoadedEngine();
