# NEOSPACE AI rulebook
#
# This file is how you guide the design assistant. Write one rule per line in
# plain English. The assistant reads the whole file before every generation,
# so a saved edit applies to the next request. No restart is needed.
#
# - Lines that start with # (like these) are notes and are ignored.
# - A leading "-" or "1." is fine and is removed.
# - Keep each rule to one sentence about one thing. Say what to do, and when.
# - Maximum 600 characters per rule and about 12,000 characters in total.
#   Rules over the limit are skipped; /health reports how many were skipped.
#
# What belongs here: guidance the assistant should normally follow.
# What does NOT belong here: anything that must never be broken (safe spans,
# loads, what needs support). Written rules are followed most of the time, not
# always. Hard limits have to be enforced by the checker in Unity.
#
# The assistant can only fill in the DesignSpec (kind, size, levels, bays,
# colours, back and side panels, position). A rule about something outside
# that, such as twist beams or uneven shelves, cannot take effect yet.
#
# Examples of well-formed rules. Remove the leading # to switch one on, and
# replace the numbers with your real ones:
#
# Beds wider than 1600 mm use at least 3 bays.
# Shelves taller than 1500 mm always have a back panel.
# Never place a desk with its back facing the room centre; desks face a wall.
# When the user gives a wall length, the furniture's width must not exceed it.

