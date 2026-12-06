Feature: Transparency detection
  A GIF uses transparency when any frame sets a transparent color index.

  Scenario Outline: HasTransparency follows the graphic control extensions
    Given a player with the fixture GIF "<gif>" loaded
    Then the player <reports> transparency

    Examples:
      | gif                    | reports      |
      | opaque                 | reports no   |
      | transparent            | reports      |
      | transparent_last_frame | reports      |

  Scenario: The sample GIF uses transparency
    Given a player with the sample GIF loaded
    Then the player reports transparency
