"""Postal, supermarket, service-station and diner assemblies on registered furniture finishes."""
import json
from pathlib import Path
from models import metal, paint, polymer, textile, timber
from retail_stock import printed_card, round_stock, tube
from retail_fixtures import cellar_rack, chilled_counter, garment_rail, paint_counter, periodicals, propagation_bench


def parcel(m,x,y,z,w,h,d):
    m.box((x,y+h/2,z),(w,h,d),timber("tan"))
    m.box((x,y+h+.002,z),(w*.16,.004,d),paint("brown_1"))
    m.box((x,y+h/2,z+d*.5+.002),(w*.16,h,.004),paint("brown_1"))
    m.box((x+w*.25,y+h+.002,z),(.078,.005,.058),paint("cream"))


def postal_counter(m):
    m.box((0,.07,0),(1.86,.14,.69),metal("grey"))
    m.box((0,.51,.016),(1.94,.77,.68),timber("wood_1"),.012)
    m.box((0,.925,0),(2.00,.066,.77),polymer("cream"),.016)
    printed_card(m,.14,.59,.362,.68,.33,13)
    # Parcel scale has a stainless weighing deck, pedestal, and customer-facing readout.
    m.box((-.54,.991,.035),(.59,.067,.46),polymer("grey"),.009)
    m.box((-.54,1.045,.035),(.61,.042,.48),metal(),.009)
    parcel(m,-.56,1.066,.015,.305,.178,.22)
    tube(m,(-.73,.963,-.26),(-.73,1.31,-.26),.026,metal())
    m.box((-.71,1.319,-.246),(.28,.137,.092),polymer("charcoal"),.008)
    m.box((-.71,1.321,-.195),(.209,.078,.008),paint("sagegreen"))
    for col in range(4):
        m.box((.01+col*.203,1.15,-.248),(.023,.376,.209),timber())
    for row in range(3):
        m.box((.315,.983+row*.172,-.247),(.64,.023,.214),timber())
    for j in range(3):
        m.box((.115+j*.203,1.055,-.218),(.135,.057,.14),paint(("cream","paleblue","white")[j]))
    parcel(m,.74,.961,.085,.28,.135,.205)


def checkout_lane(m):
    m.box((0,.10,0),(2.48,.20,.65),polymer("charcoal"))
    m.box((0,.515,0),(2.59,.65,.71),paint("field_green"),.015)
    m.box((0,.872,0),(2.64,.070,.79),metal("grey"),.012)
    m.box((-.52,.913,0),(1.45,.026,.61),polymer("charcoal"),.008)
    for side in (-1,1):
        m.box((-.52,.932,side*.34),(1.5,.043,.035),metal())
    # Bagging surface and roller bars lie beyond the scanner in one continuous counter.
    for col in range(6):
        x=.73+col*.088
        tube(m,(x,.933,-.295),(x,.933,.295),.034,metal("lightgray"))
    m.box((.412,.928,0),(.36,.046,.51),polymer("charcoal"),.009)
    m.box((.412,.954,0),(.252,.008,.343),paint("navy_1"))
    tube(m,(.30,.909,-.30),(.30,1.24,-.30),.033,metal("grey"))
    m.box((.30,1.261,-.29),(.404,.25,.068),polymer("charcoal"),.012)
    m.box((.30,1.266,-.25),(.35,.186,.008),paint("paleblue"))
    for row in range(3):m.box((.236,1.314-row*.043,-.243),(.17-row*.024,.012,.004),paint("navy_1"))
    m.box((.45,.996,.284),(.13,.062,.15),polymer("charcoal"),.012)
    printed_card(m,-.77,.58,.361,.56,.32,14)
    for j in range(3):
        m.box((.83+j*.11,.55,.362),(.067,.23,.01),paint("sagegreen"))


def coffee_island(m):
    m.box((0,.09,0),(1.69,.18,.65),polymer("charcoal"))
    m.box((0,.47,0),(1.80,.63,.70),timber("brown_1"),.012)
    m.box((0,.82,0),(1.86,.067,.76),polymer("cream"),.016)
    printed_card(m,0,.49,.356,.54,.27,16)
    m.box((-.31,.897,-.01),(.79,.087,.56),metal(),.008)
    m.box((-.31,1.115,-.20),(.77,.43,.21),metal("charcoal"),.015)
    m.box((-.31,1.318,-.03),(.83,.18,.50),metal("grey"),.023)
    for x in (-.51,-.12):
        round_stock(m,x,1.414,-.11,[(0,.065,None),(.017,.08,None),(.09,.121,polymer("brown_1")),(.216,.121,polymer("brown_1")),(.235,.124,None)],polymer("charcoal"),12)
        round_stock(m,x,1.171,.105,[(0,.027,None),(.066,.046,None)],metal(),10)
        for j in range(4):m.box((x-.065+j*.042,.947,.11),(.009,.011,.17),metal("grey"))
        m.box((x,1.314,.223),(.094,.066,.013),polymer("charcoal"))
    for ix,x in enumerate((.235,.385,.535)):
        for j in range(5-ix):round_stock(m,x,.854+j*.018,.06,[(0,.042,None),(.092,.055,None),(.103,.059,None)],paint("cream"),10)
    for j in range(2):
        m.box((.58,1.01,-.185+j*.14),(.27,.31,.105),paint(("sagegreen","cream")[j]))
    printed_card(m,.60,1.35,-.212,.33,.34,16)
    tube(m,(.59,.85,-.233),(.59,1.40,-.233),.013,metal())


def diner_booth(m):
    for side in (-1,1):
        z=side*.735
        m.box((0,.185,z),(1.28,.37,.49),timber("brown_1"),.02)
        m.pad((0,.425,z),(1.35,.128,.50),textile("brick_1"),textile("cream"))
        back=side*1.007
        m.box((0,.637,back),(1.35,.77,.13),polymer("cream"),.034)
        m.pad((0,.72,back-side*.063),(1.28,.45,.11),textile("terracotta"),textile("brick_1"))
        for seam in (-.50,-.30,-.10,.10,.30,.50):
            tube(m,(seam,.530,back-side*.116),(seam,.903,back-side*.116),.0045,textile("brick_1"),6)
    round_stock(m,0,0,0,[(0,.242,None),(.039,.258,None),(.065,.079,None),(.726,.064,None)],metal("grey"),15)
    m.box((0,.753,0),(1.18,.054,.617),metal("lightgray"),.02)
    m.box((0,.788,0),(1.17,.026,.608),polymer("cream"),.011)
    printed_card(m,-.343,.902,-.025,.15,.202,15)
    m.box((-.343,.810,-.035),(.169,.026,.09),metal())
    for j,(tone,h) in enumerate((("brick_1",.141),("softyellow",.127))):
        round_stock(m,.346+j*.076,.802,-.106,[(0,.029,None),(h*.7,.031,None),(h*.87,.016,None),(h,.016,paint("white"))],polymer(tone),10)


# Each value is the bounding envelope reserved from other props, doors, stairs and aisle approaches.
_recipes={"chilled-counter":chilled_counter,"cellar-rack":cellar_rack,"periodicals":periodicals,"plant-bench":propagation_bench,
          "paint-mixer":paint_counter,"garment-rail":garment_rail,"post-counter":postal_counter,"checkout-lane":checkout_lane,
          "coffee-island":coffee_island,"diner-booth":diner_booth}
from shop_workrooms import WORKROOMS
_recipes.update(WORKROOMS)
_catalog=Path(__file__).resolve().parents[2]/"assets/furniture_craft/retail-catalog.json"
RETAIL_PIECES={s["id"]:(_recipes[s["id"].removeprefix("retail-")],s["size"]) for s in json.loads(_catalog.read_text())}
