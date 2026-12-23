#pragma once

#include <cstdint>

#if defined(_MSC_VER) && !defined(__clang__)
#include <windows.h>
#define AS_HAS_GUARD 1
#else
#define AS_HAS_GUARD 0
#endif

namespace
{
// ACL trusts the offsets of a clip, a damaged one reads outside of its buffer and that ends the program.
// Only MSVC can catch it. False when it happened, what the decoder had allocated is lost then.
template<class decoder_type>
bool as_guarded(const decoder_type& decode)
{
#if AS_HAS_GUARD
	__try
	{
		decode();
		return true;
	}
	__except (GetExceptionCode() == EXCEPTION_ACCESS_VIOLATION || GetExceptionCode() == EXCEPTION_INT_DIVIDE_BY_ZERO ? EXCEPTION_EXECUTE_HANDLER : EXCEPTION_CONTINUE_SEARCH)
	{
		return false;
	}
#else
	decode();
	return true;
#endif
}

inline int as_values_count(uint64_t samples, uint64_t sample_size)
{
	return sample_size != 0 && samples <= INT32_MAX / sizeof(float) / sample_size ? int(samples * sample_size) : 0;
}
}
