Feature: Pixel buffers and result structs

  Scenario: A pixel buffer is reference counted
    Given a player with the sample GIF loaded
    Then a buffer can be retained, copied and released twice

  Scenario: A default pixel buffer is empty
    Then a default pixel buffer is invalid and empty

  Scenario: Result structs have safe defaults
    Then the frame advance result structs default to zero
    And the frame advance result structs keep their constructor values

  Scenario: A backend that is unavailable here returns no player
    Then creating a player with the D3D9Ex backend returns null
