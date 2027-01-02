# Next release · Hotspot feedback first

Start with the [GPU panel discussion](https://www.reddit.com/r/buildinpublic/comments/1yz4sn3/why_subtracting_two_peak_temperatures_can_hide_a/) and [sustained gap question](https://www.reddit.com/r/IMadeThis/comments/1yz0qm4/i_made_a_windows_tool_that_lets_you_check_gpu/19v0iwuq2j7vn/).

- Try **Hot spot +9 °C** and **Above GPU temp** at the smallest window size. Label the current gap and the widest paired gap separately.
- Show the two simultaneous readings and timestamp behind the widest gap. Test 67/76 followed by 72/77. The widest gap is 9 °C and the live gap is 5 °C.
- Explain missing, unsupported and rejected samples on hover. Plausible but mistimed driver readings can still slip through.
- Evaluate a gap trend and a sustained deviation warning against the same GPU at comparable load and power. Require enough samples. A temperature gap alone cannot diagnose thermal paste or mounting issues.

Keep the existing polling cadence. Check missing data, sensor recovery, saved sessions, and a physical RX 6700 XT.
