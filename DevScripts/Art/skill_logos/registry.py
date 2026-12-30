"""The list of every logo, filled by the @logo of the functions that draw them"""
LOGOS = {}      # (skill, design, size): function that draws it on a Canvas


def logo(skill, design, size):
    def add(function):
        LOGOS[(skill, design, size)] = function
        return function
    return add
